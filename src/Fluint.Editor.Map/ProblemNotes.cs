//
// ProblemNotes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     Says at an object what is wrong with it: one sentence, a button with what repairs it, and one to say that it is meant. There is one note at a time, for what the last
///     change has brought. All others are only counted, in a quiet line at the bottom of the view that leads from one to the next. It shows what the rules for notes find,
///     see <see cref="ILevelRule.IsForNotes" />. Agents have <c>level-check</c>, <c>level-repair</c> and <c>level-accept</c>.
/// </summary>
/// <remarks>
///     It looks beside the picture, at a copy that follows the level, a moment after the last change. On the thread of the picture it only reads what has changed, in slices.
/// </remarks>
public sealed class ProblemNotes(ILevelChecker? checker = null, IBackground? background = null, ILocalizationManager? texts = null, TimeProvider? clock = null) : IMapOverlay
{
    // Somebody who changes one thing after the other is not finished.
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(0.3);

    // Of each picture, to read what has changed.
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(0.4);

    // Of two objects, the smaller one is marked. When it is at least this part of the other, both are.
    private const float SameSize = 0.6f;

    private const string Next = "/next", Close = "/close", Meant = "/meant";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Following? _following;
    private (LevelDocument? Document, long Revision) _seen;
    private long _changed;
    private IBackgroundWork? _work;
    private ImmutableArray<LevelFinding> _all = [];
    private Found? _open;
    private bool _isShown, _isAway = true;
    private string? _view;
    private string? _pressed;
    private bool _isLooking;

    // What the line says, worked out once: for which problems, which of them is open, the words and how wide they are.
    private (ImmutableArray<LevelFinding> All, Found? Open, string Text, float Width, bool IsQuiet) _line;

    /// <summary>A problem without what was measured: whether it is the same one as before.</summary>
    private readonly record struct Key(string Code, StableId First, StableId Second)
    {
        public static Key Of(LevelFinding finding)
        {
            return new Key(finding.Code, finding.About[0], finding.About[^1]);
        }
    }

    /// <summary>The copy of one level. Only the other thread uses what is in it, one piece of work at a time.</summary>
    private sealed class Following
    {
        public Following(LevelDocument level)
        {
            Follower = new LevelFollower(level);
            Problems = new LevelProblems(Follower.NewCopy());
        }

        public LevelFollower Follower { get; }

        public LevelProblems Problems { get; }

        /// <summary>What the person has been shown or told the number of. Null before the first time.</summary>
        public HashSet<Key>? Known { get; set; }

        public Result? Result { get; set; }

        /// <summary>Something failed. It is not tried again and again.</summary>
        public bool IsBroken { get; set; }
    }

    private sealed record Result(ImmutableArray<LevelFinding> All, HashSet<Key> Keys, IReadOnlyList<LevelFinding> Fresh, long Revision);

    /// <summary>The problem whose note is open, and how its objects were when it was found.</summary>
    private sealed class Found(LevelFinding finding, (Pose Pose, Solid? Solid)[] objects)
    {
        public LevelFinding Finding => finding;

        public IReadOnlyList<LevelRepair>? Repairs { get; set; }

        /// <summary>The boxes to mark, and first of all that around the smaller object, where the note stands.</summary>
        public LevelBounds[] Boxes { get; init; } = [];

        public NoteCard? Card { get; set; }

        public bool IsAsFound(LevelDocument document)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                if (!document.Registry.TryGetEntity(finding.About[i], out var entity) || StateOf(document, entity) is var now && (now.Pose != objects[i].Pose || !ReferenceEquals(now.Solid, objects[i].Solid)))
                {
                    return false;
                }
            }

            return true;
        }

        public static (Pose Pose, Solid? Solid) StateOf(LevelDocument document, Entity entity)
        {
            return (document.PoseOf(entity), document.TryGetSolid(entity, out var solid) ? solid : null);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Looking
    // ---------------------------------------------------------------------------------------------------------

    public void Update(IMapContext context)
    {
        if (checker == null || background == null)
        {
            return;
        }

        _isAway = !context.State.ShowsProblems || context.State.Stage != null || context.State.IsGuided; // Between two steps something is always half done.
        if (!context.State.ShowsProblems && _following != null)
        {
            Forget();
        }

        if (_isAway)
        {
            return;
        }

        var document = context.Document;
        if (_seen != (document, document.ContentRevision))
        {
            if (_seen.Document != document)
            {
                Forget();
            }

            (_seen, _changed) = ((document, document.ContentRevision), _clock.GetTimestamp());
        }

        var following = _following ??= new Following(document);
        if (_work is { HasEnded: true })
        {
            _work = null;
            Take(context, following);
        }

        // One after the other, because both use the copy.
        if (_work == null && !following.IsBroken)
        {
            if (following.Follower.HasNews)
            {
                if (context.Session.History.Transaction == null && _clock.GetElapsedTime(_changed) >= Quiet && following.Follower.Read(Slice))
                {
                    Look(following);
                }
            }
            else if (_open is { Repairs: null } found)
            {
                AskForRepairs(following, found);
            }
        }

        _isShown = _open is { Repairs: not null } open && open.IsAsFound(document) && context.RoomForNotes switch { NoteRoom.New => true, NoteRoom.Same => _isShown, _ => false };
        _view = _isShown || !_all.IsEmpty ? ViewOf(context) : null;
    }

    private void Forget()
    {
        // What still runs keeps its own copy, and nobody reads the result.
        (_following, _work, _open, _isShown, _all, _view) = (null, null, null, false, [], null);
        _seen = default;
    }

    // Always in the same view: the first 3D view, or the first one when there is none.
    private static string? ViewOf(IMapContext context)
    {
        string? best = null;
        foreach (var view in context.State.Panes.Keys)
        {
            if (!context.IsFinished(view) && (best == null || Rank(view).CompareTo(Rank(best)) < 0))
            {
                best = view;
            }
        }

        return best;

        (bool, int) Rank(string view)
        {
            return (context.State.DirectionOf(view) != LevelView.Perspective, int.TryParse(view, out var number) ? number : int.MaxValue);
        }
    }

    private void Look(Following following)
    {
        var news = following.Follower.Take();
        var known = following.Known;
        IEnumerator<object?>? telling = null;
        var isTold = false;
        _isLooking = true;
        _work = background!.Start("problems", () =>
        {
            var problems = following.Problems;
            if (telling != null || !isTold)
            {
                telling ??= news.Telling(problems.Document).GetEnumerator();
                for (var pace = new Pace(); telling.MoveNext();)
                {
                    if (pace.IsOver)
                    {
                        return true;
                    }
                }

                (telling, isTold) = (null, true);
                problems.Notice(news.Changed, news.HasPrefabs);
                return true;
            }

            if (checker!.Look(problems))
            {
                return true;
            }

            following.Result = new Result(problems.Findings, [.. problems.Findings.Select(Key.Of)], known == null ? [] : [.. problems.Findings.Where(finding => !known.Contains(Key.Of(finding)))], news.Revision);
            return false;
        });
    }

    private void AskForRepairs(Following following, Found found)
    {
        _isLooking = false;
        Steps<IReadOnlyList<IReadOnlyList<LevelRepair>>>? steps = null;
        _work = background!.Start("repairs", () =>
        {
            var isMore = false;
            try
            {
                steps ??= checker!.BeginRepairs(following.Problems.Document, [found.Finding]);
                isMore = steps.Next();
            }
            finally
            {
                if (!isMore)
                {
                    found.Repairs = steps is { HasResult: true } ? steps.Result[0] : []; // Without any there is still the sentence.
                }
            }

            return isMore;
        });
    }

    private void Take(IMapContext context, Following following)
    {
        if (following.Result is not { } result)
        {
            // It was about repairs, or a step has failed before it had a result.
            following.IsBroken = _isLooking;
            return;
        }

        following.Result = null;
        if (result.Revision != context.Document.ContentRevision)
        {
            return; // Something was changed meanwhile, so it looks once more.
        }

        var isFirst = following.Known == null;
        following.Known = result.Keys;
        _all = result.All;
        if (_open is { } open)
        {
            // Who reads a note does not want to see another one in its place because something else has changed.
            var same = _all.FirstOrDefault(finding => finding.IsSameAs(open.Finding));
            if (!ReferenceEquals(same, open.Finding) || !open.IsAsFound(context.Document))
            {
                Open(context, same);
            }
        }

        if (_open != null)
        {
            return;
        }

        // What is often meant is only counted. The others come first in the list.
        List<LevelFinding> fresh = [.. (isFirst ? _all : result.Fresh).Where(finding => !finding.IsOftenMeant)];
        if (fresh.Count > 0 && (isFirst ? fresh.Count == 1 : fresh.TrueForAll(finding => finding.About.Any(fresh[0].About.Contains))))
        {
            // What somebody has just done to one object. When much has come at once, the line says how much.
            Open(context, fresh[0]);
        }
    }

    private void Open(IMapContext context, LevelFinding? finding)
    {
        _open = null;
        var document = context.Document;
        if (finding == null || !finding.About.All(id => document.Registry.TryGetEntity(id, out _)))
        {
            return;
        }

        var objects = finding.About.Select(id => document.Registry.TryGetEntity(id, out var entity) ? entity : default).ToArray();
        var boxes = objects.Select(entity => document.BoundsOf(entity) ?? new LevelBounds(document.PoseOf(entity).Position, document.PoseOf(entity).Position)).ToArray();
        Array.Sort(boxes, (a, b) => a.Size.Length().CompareTo(b.Size.Length()));
        if (boxes.Length > 1 && boxes[0].Size.Length() < boxes[1].Size.Length() * SameSize)
        {
            boxes = [boxes[0]]; // A large wall around everything would only be in the way.
        }

        _open = new Found(finding, [.. objects.Select(entity => Found.StateOf(document, entity))]) { Boxes = boxes };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Where it is
    // ---------------------------------------------------------------------------------------------------------

    // It is laid out when it is drawn for the first time, because only the painter knows how wide words are. Before that nobody can have clicked it.
    private NoteCard.Place? NoteIn(MapView view, IMapPainter? painter = null)
    {
        if (!_isShown || view.Id != _view || _open is not { Repairs: { } repairs } found || (found.Card == null && painter == null) || !TryPlace(view, found.Boxes[0], out var least, out var most))
        {
            return null;
        }

        found.Card ??= new NoteCard(found.Finding.Short!.In(texts), [.. repairs.Select(repair => (repair.Id, repair.Title.In(texts))), (Meant, texts.Text("note.meant", "On purpose"))], repairs.Count, Close, painter!.WidthOf);
        return found.Card.In(view, least, most);
    }

    private static bool TryPlace(MapView view, LevelBounds box, out Vector2 least, out Vector2 most)
    {
        (least, most) = (new Vector2(float.PositiveInfinity, float.PositiveInfinity), new Vector2(float.NegativeInfinity, float.NegativeInfinity));
        for (var i = 0; i < 8; i++)
        {
            if (!view.TryToScreen(CornerOf(box, i), out var at))
            {
                return false; // It is behind the viewer, at least in part.
            }

            (least, most) = (Vector2.Min(least, at), Vector2.Max(most, at));
        }

        return most.X > 0 && most.Y > 0 && least.X < view.Size.X && least.Y < view.Size.Y;
    }

    private static Vector3 CornerOf(LevelBounds box, int corner)
    {
        return new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
    }

    /// <summary>The line that counts: with several problems, or with one whose note is not to be seen.</summary>
    private (string Text, Vector2 From, Vector2 Size, bool IsQuiet)? LineIn(MapView view, IMapPainter? painter = null)
    {
        if (_isAway || view.Id != _view || _all.IsEmpty || (_all.Length == 1 && NoteIn(view, painter) != null))
        {
            return null;
        }

        var open = _isShown ? _open : null;
        if (_line.All != _all || _line.Open != open)
        {
            if (painter == null)
            {
                return null;
            }

            var index = open == null ? -1 : _all.IndexOf(open.Finding);
            var overlaps = _all.Count(finding => finding is { IsOftenMeant: true, Code: "overlap" });
            var text = index >= 0 ? texts.Text("note.of", "{0} of {1}", index + 1, _all.Length)
                : overlaps == 0 ? Problems(_all.Length)
                : overlaps == _all.Length ? Overlaps(overlaps)
                : $"{Problems(_all.Length - overlaps)}, {Overlaps(overlaps)}";
            _line = (_all, open, text, painter.WidthOf(text, NoteCard.Small) + 34, index < 0 && _all.All(finding => finding.IsOftenMeant));
        }

        var size = new Vector2(_line.Width, 22);
        return (_line.Text, new Vector2(MathF.Round((view.Size.X - size.X) / 2), view.Size.Y - size.Y - 10), size, _line.IsQuiet);

        string Problems(int count)
        {
            return count == 1 ? texts.Text("note.one", "1 problem") : texts.Text("note.count", "{0} problems", count);
        }

        string Overlaps(int count)
        {
            return count == 1 ? texts.Text("note.one_overlap", "1 overlap") : texts.Text("note.overlaps", "{0} overlaps", count);
        }
    }

    private static bool IsIn(Vector2 point, Vector2 from, Vector2 size)
    {
        return point.X >= from.X && point.Y >= from.Y && point.X < from.X + size.X && point.Y < from.Y + size.Y;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mouse
    // ---------------------------------------------------------------------------------------------------------

    private string? At(MapView view, Vector2 point)
    {
        return NoteIn(view) is { } note && IsIn(point, note.From, note.Card.Size) ? note.Card.At(point - note.From) ?? "" : LineIn(view) is { } line && IsIn(point, line.From, line.Size) ? Next : null;
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        // Somebody who draws does not mean the line.
        return !_isAway && _view == context.View.Id && At(context.View, point) != null && context.RoomForNotes != NoteRoom.None;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        _pressed = At(context.View, point);
    }

    public void Release(IMapContext context, Vector2 point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (string.IsNullOrEmpty(pressed) || At(context.View, point) != pressed)
        {
            return;
        }

        if (pressed == Next)
        {
            GoTo(context, _isShown && _open is { } last ? (_all.IndexOf(last.Finding) + 1) % _all.Length : 0);
        }
        else if (pressed == Close)
        {
            _open = null;
        }
        else if (_open is { } found)
        {
            if (pressed == Meant)
            {
                Do(LevelJson.Serialize(new { op = "accept_problem", problem = found.Finding.Code, objects = found.Finding.About.Select(id => id.ToString()) }), texts.Text("note.meant", "On purpose"));
            }
            else if (found.Repairs?.FirstOrDefault(repair => repair.Id == pressed) is { } repair)
            {
                Do(repair.Operations, repair.Title.In(texts));
            }
        }

        void Do(string operations, string title)
        {
            if (context.ExecuteJson(operations, title) is { Ok: true })
            {
                _all = _all.Remove(_open!.Finding);
                _open = null;
                context.Say(texts.Text("note.done", "{0}: done. Undo takes it back.", title));
            }
        }
    }

    // Moves the camera only when the object cannot be seen well from here.
    private void GoTo(IMapContext context, int index)
    {
        Open(context, _all[index]);
        if (_open is not { } found)
        {
            return;
        }

        const float edge = 24;
        var view = context.View;
        if (!TryPlace(view, found.Boxes[0], out var least, out var most) || least.X < edge || least.Y < edge || most.X > view.Size.X - edge || most.Y > view.Size.Y - edge || Vector2.Distance(least, most) < edge)
        {
            var box = found.Boxes[0];
            // Not so close that one does not see where it is.
            var around = new Vector3(1, 1, 1) * Math.Max(0.5f, box.Size.Length() * 0.4f);
            context.Session.Cameras[view.Id] = view.Framing(new LevelBounds(box.Min - around, box.Max + around));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_isAway || _view != painter.View.Id)
        {
            return;
        }

        var (note, line) = (NoteIn(painter.View, painter), LineIn(painter.View, painter));
        var hot = painter.Pointer is { } pointer ? At(painter.View, pointer) : null;
        if (note is { } card)
        {
            foreach (var box in _open!.Boxes)
            {
                Outline(painter, box);
            }

            card.Card.Draw(painter, card, hot);
        }

        if (line is { } count)
        {
            var isHot = hot == Next;
            if (isHot || !count.IsQuiet)
            {
                painter.Fill(count.From, count.From + count.Size, isHot ? ThemeColor.Hover : ThemeColor.Backdrop, isHot ? 0.95f : 0.7f, 3);
            }

            var color = isHot ? ThemeColor.Text : (CanvasColor)ThemeColor.Muted with { Opacity = count.IsQuiet ? 0.65f : 1 };
            painter.Text(count.From + new Vector2(10, 4), count.Text, color, NoteCard.Small);
            var tip = count.From + new Vector2(count.Size.X - 13, count.Size.Y / 2);
            painter.Line(tip + new Vector2(-2, -3.5f), tip + new Vector2(1.5f, 0), color, 1.2f);
            painter.Line(tip + new Vector2(1.5f, 0), tip + new Vector2(-2, 3.5f), color, 1.2f);
        }
    }

    // It shows which objects are meant, also when something is before them.
    private static void Outline(IMapPainter painter, LevelBounds box)
    {
        var color = (CanvasColor)ThemeColor.Accent with { Opacity = 0.55f };
        for (var corner = 0; corner < 8; corner++)
        {
            for (var axis = 1; axis < 8; axis <<= 1)
            {
                if ((corner & axis) == 0)
                {
                    painter.Line(CornerOf(box, corner), CornerOf(box, corner | axis), color, 1);
                }
            }
        }
    }
}
