//
// ProblemNotes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     Says at a part what is wrong with it: one sentence, the reason, and buttons with what repairs it. One note at a time, in the first 3D view. It shows what the
///     rules find that are for notes, see <see cref="ILevelRule.IsForNotes" />, with the repairs of all modules. Agents have <c>level-check</c> and <c>level-repair</c>.
/// </summary>
/// <remarks>It looks beside the picture, at a copy, a moment after the last change, and not at all in a level without anything such rules are about.</remarks>
public sealed class ProblemNotes(ILevelChecker? checker = null, IBackground? background = null, ILocalizationManager? texts = null, TimeProvider? clock = null) : IMapOverlay
{
    private const float Width = 250, Padding = 12, Gap = 14, ButtonHeight = 24, ButtonGap = 6, Line = 17, SmallLine = 16, Small = 12;

    // The name of the view and the buttons for time are above it.
    private const float Top = 44;

    // Where the card of a joint is, see the module for machines: at the right of the part, or at the left when there is no space.
    private const float Beside = 12, CardSpace = 194;

    // Somebody who changes one thing after the other is not finished.
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(0.3);

    // Of each picture, to read the level for a check.
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(0.5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private (LevelDocument? Document, long Revision) _seen;
    private long _changed;
    private bool _isWaiting;
    private (LevelCopying Copy, long Revision, IReadOnlyList<string> Rules)? _copying;
    private Look? _look, _next;
    private int _index;
    private bool _isShown;
    private string? _view;
    private (Found? Of, long Revision, Vector3[] Corners) _corners = (null, -1, []);
    private string? _pressed;
    private Func<string, float, float> _widthOf = (text, size) => text.Length * size * 0.55f;

    // Something that was found. Its repairs are worked out when it is its turn, because each is tried on a copy.
    private sealed class Found(LevelFinding finding)
    {
        public LevelFinding Finding => finding;

        public volatile IReadOnlyList<LevelRepair>? Repairs;

        public bool IsAsked;
    }

    // What was found in one state of the level. The other thread fills it, and nobody reads it before that has ended.
    private sealed class Look(LevelDocument original, long revision)
    {
        public LevelDocument Original => original;

        public long Revision => revision;

        public LevelDocument? Copy;

        public List<Found> All = [];

        public HashSet<string> Signatures = [];

        public volatile bool IsReady;
    }

    private sealed record Button(string Id, string Text, bool IsMain, Vector2 From, float Width);

    private sealed record Note(Found Found, Vector2 From, Vector2 Size, IReadOnlyList<string> Sentence, IReadOnlyList<string> Reason, IReadOnlyList<Button> Buttons, bool IsAbove, float Middle);

    public int Order => 100;

    // ---------------------------------------------------------------------------------------------------------
    // Looking
    // ---------------------------------------------------------------------------------------------------------

    public void Update(IMapContext context)
    {
        if (checker == null || background == null)
        {
            return;
        }

        var document = context.Document;
        if (_seen != (document, document.ContentRevision))
        {
            if (_seen.Document != document)
            {
                (_look, _next, _copying, _isShown) = (null, null, null, false);
            }

            (_seen, _changed, _isWaiting, _copying) = ((document, document.ContentRevision), _clock.GetTimestamp(), true, null);
        }

        if (_isWaiting && _next == null && context.Session.History.Transaction == null && _clock.GetElapsedTime(_changed) >= Quiet)
        {
            _isWaiting = false;
            Begin(document);
        }

        if (_copying is { } copying && copying.Copy.Continue(Slice))
        {
            _copying = null;
            Check(new Look(document, copying.Revision), copying.Copy, copying.Rules);
        }

        if (_next is { IsReady: true } next)
        {
            _next = null;
            Take(context, next);
        }

        if (Current is { IsAsked: false } found && _look is { } look)
        {
            AskForRepairs(look, found);
        }

        _isShown = Current?.Repairs != null && context.RoomForNotes switch { NoteRoom.New => true, NoteRoom.Same => _isShown, _ => false };
        _view = _isShown ? ViewOf(context) : null;
    }

    // Always in the same view. Decided before the views are drawn: while they are, the list of them only has those that came first.
    private static string? ViewOf(IMapContext context)
    {
        return context.State.Panes.Keys.Where(view => !context.IsFinished(view)).OrderBy(view => context.State.DirectionOf(view) != LevelView.Perspective).ThenBy(view => view.Length)
            .ThenBy(view => view, StringComparer.Ordinal).FirstOrDefault();
    }

    // Beside the picture. On its own, so that a frame in which nothing begins makes no garbage.
    private void AskForRepairs(Look look, Found found)
    {
        found.IsAsked = true;
        background!.Start("repairs", () =>
        {
            IReadOnlyList<LevelRepair> repairs = [];
            try
            {
                repairs = checker!.RepairsFor(look.Copy!, found.Finding);
            }
            finally
            {
                found.Repairs = repairs; // Without any there is still the sentence.
            }

            return false;
        });
    }

    private Found? Current => _look is { All.Count: > 0 } look ? look.All[Math.Min(_index, look.All.Count - 1)] : null;

    private void Begin(LevelDocument document)
    {
        var rules = checker!.RulesForNotes(document);
        if (rules.Count == 0)
        {
            _look = null;
            return;
        }

        _copying = (document.BeginCopyToRead(), document.ContentRevision, rules);
    }

    private void Check(Look look, LevelCopying copying, IReadOnlyList<string> rules)
    {
        _next = look;
        background!.Start("notes", () =>
        {
            try
            {
                look.Copy = copying.Finish();
                foreach (var finding in checker!.Check(look.Copy, rules).Findings.Where(finding => finding is { Short: not null, About.Count: > 0 }))
                {
                    look.All.Add(new Found(finding));
                    look.Signatures.Add(finding.Signature);
                }
            }
            finally
            {
                look.IsReady = true;
            }

            return false;
        });
    }

    private void Take(IMapContext context, Look look)
    {
        if (look.Original != context.Document)
        {
            return;
        }

        // What was left alone and is gone may come up again when it comes back.
        context.Session.LeftAlone.RemoveWhere(signature => !look.Signatures.Contains(signature));
        look.All.RemoveAll(found => context.Session.LeftAlone.Contains(found.Finding.Signature));
        // Who reads a note does not want to see another one in its place because something else has changed.
        var before = Current?.Finding;
        _look = look.All.Count > 0 ? look : null; // Nobody needs the copy any more.
        _index = before == null ? 0 : Math.Max(0, look.All.FindIndex(found => found.Finding.IsSameAs(before)));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Where it is
    // ---------------------------------------------------------------------------------------------------------

    private Note? NoteIn(IMapContext context, MapView view)
    {
        if (!_isShown || view.Id != _view || Current is not { Repairs: { } repairs } found || !TryPlace(context.Document, view, found, out var least, out var most))
        {
            return null;
        }

        var sentence = Wrap(found.Finding.Short!.In(texts), 13);
        var reason = found.Finding.Reason is { } why ? Wrap(why.In(texts), Small) : [];
        var (buttons, at) = (new List<Button>(), new Vector2(Padding, Padding + sentence.Count * Line + reason.Count * SmallLine + 10));
        foreach (var repair in repairs)
        {
            Add(repair.Id, repair.Title.In(texts), buttons.Count == 0);
        }

        Add("", texts.Text("note.leave", "Leave it"), false);
        if (_look!.All.Count > 1)
        {
            var count = texts.Text("note.count", "{0} of {1}", _look.All.IndexOf(found) + 1, _look.All.Count);
            var width = _widthOf(count, Small) + 16;
            at = at.X + width > Width - Padding ? new Vector2(Padding, at.Y + ButtonHeight + ButtonGap) : at;
            buttons.Add(new Button(Next, count, false, at with { X = Width - Padding - width + 8 }, width));
        }

        var size = new Vector2(Width, at.Y + ButtonHeight + Padding);
        var middle = (least.X + most.X) / 2;
        // The card of a joint stays free.
        var x = most.X + CardSpace > view.Size.X ? Math.Max(middle - Width / 2, least.X - Beside) : Math.Min(middle - Width / 2, most.X + Beside - Width);
        var isAbove = least.Y - Gap - size.Y >= Top || most.Y + Gap + size.Y > view.Size.Y - 8;
        var y = isAbove ? least.Y - Gap - size.Y : most.Y + Gap;
        var from = new Vector2(MathF.Round(Math.Clamp(x, 8, Math.Max(8, view.Size.X - size.X - 8))), MathF.Round(Math.Clamp(y, Top, Math.Max(Top, view.Size.Y - size.Y - 8))));
        return new Note(found, from, size, sentence, reason, buttons, isAbove, middle);

        void Add(string id, string text, bool isMain)
        {
            var width = _widthOf(text, 13) + 20;
            if (at.X > Padding && at.X + width > Width - Padding)
            {
                at = new Vector2(Padding, at.Y + ButtonHeight + ButtonGap);
            }

            buttons.Add(new Button(id, text, isMain, at, width));
            at.X += width + ButtonGap;
        }
    }

    private const string Next = "/next";

    // The part goes along while the level runs, and the note with it.
    private bool TryPlace(LevelDocument document, MapView view, Found found, out Vector2 least, out Vector2 most)
    {
        (least, most) = (new Vector2(float.PositiveInfinity, float.PositiveInfinity), new Vector2(float.NegativeInfinity, float.NegativeInfinity));
        if (!document.Registry.TryGetEntity(found.Finding.About[0], out var entity))
        {
            return false;
        }

        if (_corners.Of != found || _corners.Revision != document.ContentRevision)
        {
            _corners = (found, document.ContentRevision, [.. document.BoundsOf(entity)?.Corners() ?? [document.PoseOf(entity).Position]]);
        }

        var part = document.Motion.PartOf(entity);
        foreach (var corner in _corners.Corners)
        {
            if (!view.TryToScreen(part?.Motion.Moved(corner).ToVector3() ?? corner, out var at))
            {
                return false; // It is behind the viewer, at least in part.
            }

            (least, most) = (Vector2.Min(least, at), Vector2.Max(most, at));
        }

        return most.X > 0 && most.Y > 0 && least.X < view.Size.X && least.Y < view.Size.Y;
    }

    private List<string> Wrap(string text, float size)
    {
        var lines = new List<string>();
        foreach (var word in text.Split(' '))
        {
            if (lines.Count > 0 && _widthOf($"{lines[^1]} {word}", size) <= Width - Padding * 2)
            {
                lines[^1] = $"{lines[^1]} {word}";
            }
            else
            {
                lines.Add(word);
            }
        }

        return lines;
    }

    private static Button? At(Note note, Vector2 point)
    {
        var inside = point - note.From;
        return note.Buttons.FirstOrDefault(button => inside.X >= button.From.X && inside.Y >= button.From.Y && inside.X < button.From.X + button.Width && inside.Y < button.From.Y + ButtonHeight);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mouse
    // ---------------------------------------------------------------------------------------------------------

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return NoteIn(context, context.View) is { } note && point.X >= note.From.X && point.Y >= note.From.Y && point.X < note.From.X + note.Size.X && point.Y < note.From.Y + note.Size.Y;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        _pressed = NoteIn(context, context.View) is { } note ? At(note, point)?.Id : null;
    }

    public void Release(IMapContext context, Vector2 point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed == null || NoteIn(context, context.View) is not { } note || At(note, point)?.Id != pressed)
        {
            return;
        }

        var found = note.Found;
        if (pressed == Next)
        {
            _index = (_look!.All.IndexOf(found) + 1) % _look.All.Count;
        }
        else if (pressed.Length == 0)
        {
            context.Session.LeftAlone.Add(found.Finding.Signature);
            _look!.All.Remove(found);
        }
        // Somebody may have moved it a moment ago, and the repair does not know that yet.
        else if (_look!.Revision == context.Document.ContentRevision && found.Repairs!.FirstOrDefault(repair => repair.Id == pressed) is { } repair)
        {
            var title = repair.Title.In(texts);
            if (context.ExecuteJson(repair.Operations, title) is { Ok: true })
            {
                _look.All.Remove(found);
                context.Say(texts.Text("note.done", "{0}: done. Undo takes it back.", title));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (!_isShown || painter.View.Id != _view)
        {
            return;
        }

        _widthOf = painter.WidthOf;
        if (NoteIn(context, painter.View) is not { } note)
        {
            return;
        }

        var (from, to) = (note.From, note.From + note.Size);
        // A small tip shows which part is meant.
        var tip = Math.Clamp(note.Middle, from.X + 14, to.X - 14);
        var (edge, end) = note.IsAbove ? (to.Y, to.Y + 7) : (from.Y, from.Y - 7);
        painter.Triangle(new Vector2(tip - 7, edge), new Vector2(tip + 7, edge), new Vector2(tip, end), ThemeColor.Raised);
        painter.Fill(from, to, ThemeColor.Raised, 1, 6);
        var at = from + new Vector2(Padding, Padding - 1);
        foreach (var line in note.Sentence)
        {
            painter.Text(at, line, ThemeColor.Text);
            at.Y += Line;
        }

        at.Y += 2;
        foreach (var line in note.Reason)
        {
            painter.Text(at, line, ThemeColor.Muted, Small);
            at.Y += SmallLine;
        }

        var hot = painter.Pointer is { } pointer ? At(note, pointer) : null;
        foreach (var button in note.Buttons)
        {
            var (corner, isHot, isNext) = (from + button.From, button == hot || button.Id == hot?.Id, button.Id == Next);
            if (button.IsMain || isHot)
            {
                painter.Fill(corner, corner + new Vector2(button.Width, ButtonHeight), button.IsMain ? ThemeColor.Accent : ThemeColor.Hover, button.IsMain ? isHot ? 0.28f : 0.16f : 1, 4);
            }

            var size = isNext ? Small : 13;
            painter.Text(corner + new Vector2((button.Width - painter.WidthOf(button.Text, size)) / 2, (ButtonHeight - size) / 2 - 1), button.Text,
                button.IsMain ? ThemeColor.Accent : isHot ? ThemeColor.Text : ThemeColor.Muted, size);
        }
    }
}
