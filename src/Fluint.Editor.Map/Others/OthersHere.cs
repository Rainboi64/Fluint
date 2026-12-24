//
// OthersHere.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Others;

/// <summary>Who else works in the level: what to call them, their colours, where their cursors are now and what glows because of them.</summary>
/// <remarks>
///     It reads the <see cref="LevelWork" /> of everybody and keeps only what is about the screen, so nothing is lost when
///     the module is replaced. It draws over the finished pictures of the views, which are not drawn again for it. While nobody
///     else is here it does nothing.
/// </remarks>
public sealed class OthersHere(MapController map, ILocalizationManager? texts)
{
    /// <summary>All in milliseconds: how long a cursor needs to a new place, rests there, and takes to fade, and how long a change glows.</summary>
    public const int Glide = 300, Rest = 20_000, Fade = 800, Glow = 1500;

    /// <summary>
    ///     An agent that did nothing for this many milliseconds has left. It says no goodbye, and it may think for a while. People
    ///     stay until their session is closed.
    /// </summary>
    public const int Gone = 5 * 60_000;

    // The mouse moves in every frame, and finding the surface under it takes a while in a large level.
    private const int PointEvery = 100;

    private readonly List<Somebody> _all = [];
    private readonly KeepInSight _camera = new(map, texts);
    private readonly Marks _marks = new(map);
    private readonly Held _held = new(map);
    private readonly List<(Vector2 From, Vector2 To)> _tags = [];
    private long _now, _pointedAt;
    private (string, LevelView, Vector2, LevelCamera) _pointed;

    /// <summary>Everybody except the person at the screen, in the order in which they came.</summary>
    public IReadOnlyList<Somebody> All => _all;

    /// <summary>Everybody's colour is chosen so that it differs from the person's own in this theme.</summary>
    public ThemeValues Theme
    {
        get;
        set
        {
            if (ReferenceEquals(value, field))
            {
                return;
            }

            field = value;
            var done = new List<Somebody>();
            foreach (var other in _all.OrderBy(other => !other.IsElsewhere))
            {
                Colour(other, done);
                done.Add(other);
            }
        }
    } = new();

    /// <summary>Once per frame.</summary>
    /// <param name="now">See <see cref="LevelWork.Now" />.</param>
    /// <param name="seconds">Since the last frame.</param>
    public void Update(long now, double seconds)
    {
        _now = now;
        ShowOwnPointer();
        FollowPeople();
        foreach (var other in _all)
        {
            if (other.Work.Version != other.Version)
            {
                other.Version = other.Work.Version;
                if (other.Work.Pointer is { } pointer && !ReferenceEquals(pointer, other.Pointer))
                {
                    // From wherever it is at this moment, so a hundred quick edits make one movement and not a queue of them.
                    (other.From, other.Pointer, other.Since) = (other.PlaceAt(now) ?? pointer.Position, pointer, now);
                }

                _marks.Add(other);
            }
        }

        _marks.Update(now);
        _held.Update(_all);
        _camera.Update(seconds);
    }

    /// <summary>Draws the cursors, what glows and what is held over one view.</summary>
    public void Draw(IMapPainter painter)
    {
        if (_all.Count == 0 || map.State.Others.AreHidden)
        {
            return;
        }

        _marks.Draw(painter, _now);
        _held.Draw(painter);
        _tags.Clear();
        var own = map.HasPointer && map.View.Id == painter.View.Id ? map.Pointer : (Vector2?)null;
        foreach (var other in _all)
        {
            // Who points in a flat view says nothing about the depth, so only the views along the same axis can show it.
            var isShown = other.Pointer?.View is not { } from || from == LevelView.Perspective
                || (painter.View.IsFlat && new MapView(from, default, default).Depth == painter.View.Depth);
            if (isShown && other.PlaceAt(_now) is { } place && other.OpacityAt(_now) is > 0 and var opacity)
            {
                Cursor.Draw(painter, place, other, opacity, own, _tags);
            }
        }
    }

    // The person's own pointer, for the agents: "make this one higher". It stays where it was when the mouse goes to the chat.
    private void ShowOwnPointer()
    {
        if (!map.HasPointer || _now - _pointedAt < PointEvery)
        {
            return;
        }

        var view = map.View;
        var pointed = (view.Id, view.Direction, map.Pointer, view.Camera);
        if (pointed == _pointed)
        {
            return;
        }

        (_pointed, _pointedAt) = (pointed, _now);
        var (place, there) = view.IsFlat ? (view.ToWorld(map.Pointer), map.Hovered)
            : map.PickSurface(map.Pointer) is var hit ? (hit.Point, hit.Id) : default;
        map.Session.Work.PointAt(place, null, view.Direction, there);
    }

    // The other users of this program, and in a shared level everybody at the other ones.
    private void FollowPeople()
    {
        var (sessions, people) = (map.Document.Sessions, map.Document.Sharing?.People ?? []);
        if (_all.Count == 0 && sessions.Count < 2 && people.Length < 2)
        {
            return;
        }

        var here = new List<Somebody>();
        foreach (var session in sessions.Where(session => session != map.Session && IsHere(session)))
        {
            Add(session.Work, session.Kind == LevelUserKind.Agent, null, ShortNameOf(session), session.Selection.Objects);
        }

        foreach (var person in people)
        {
            // An agent is here once it has done something. The person comes first, and their agent has the same colour.
            if (map.Document.Sharing!.WorkOf(person.Number, false) is { } work)
            {
                Add(work, false, person, person.Name, person.Presence.Selected);
            }

            if (map.Document.Sharing.WorkOf(person.Number, true) is { Pointer: not null } agent && _now - agent.Seen < Gone)
            {
                Add(agent, true, person, person.NameOf(true), person.AgentPresence.Selected);
            }
        }

        _all.Clear();
        _all.AddRange(here);
        return;

        void Add(LevelWork work, bool isAgent, LevelPerson? person, string name, IReadOnlyList<StableId> selected)
        {
            var known = _all.Find(other => other.Work == work);
            if (known == null)
            {
                // The lowest number and a colour that nobody has. So those who are here keep theirs when somebody comes or goes.
                var others = _all.Union(here).ToList();
                var number = Enumerable.Range(1, others.Count + 1).First(free =>
                    !others.Exists(other => string.Equals(other.Name, Numbered(name, free), StringComparison.OrdinalIgnoreCase)));
                known = new Somebody(work, Numbered(name, number), isAgent, person);
                if (person == null)
                {
                    Colour(known, others);
                }
                else
                {
                    // Everybody in a shared level should see the same colours, so an agent that nobody else sees like this makes room.
                    var elsewhere = others.Where(other => other.IsElsewhere).ToList();
                    Colour(known, elsewhere);
                    foreach (var agent in others.Where(other => !other.IsElsewhere && Colors.Between(other.Rgb, known.Rgb) < Colors.FromOthers))
                    {
                        Colour(agent, [known, .. others.Where(other => other != agent)]);
                    }
                }
            }

            known.Selected = selected;
            here.Add(known);
        }
    }

    private void Colour(Somebody one, IReadOnlyCollection<Somebody> others)
    {
        var family = one.Person == null ? null : others.FirstOrDefault(other => other.Person?.Number == one.Person.Number);
        var wanted = one.Person != null && uint.TryParse(one.Person.Color.AsSpan().TrimStart('#'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)
            ? rgb : (uint?)null;
        one.Rgb = family?.Rgb ?? Colors.Choose(Theme, [.. others.Select(other => other.Rgb)], wanted);
        one.Ink = Colors.InkOn(one.Rgb, Theme);
    }

    private bool IsHere(LevelSession session)
    {
        return session.Kind != LevelUserKind.Agent || _now - session.Work.Seen < Gone || session.History.Transaction != null;
    }

    // Agents are known as "name (connection number)", which says nothing to a person.
    private static string ShortNameOf(LevelSession session)
    {
        var user = session.User;
        return user.EndsWith(')') && user.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? user[..end] : user;
    }

    private static string Numbered(string name, int number)
    {
        return number == 1 ? name : $"{name} {number}";
    }
}

/// <summary>Somebody else in the level, as the views show them.</summary>
public sealed class Somebody(LevelWork work, string name, bool isAgent, LevelPerson? person)
{
    /// <summary>What they do. It is also what tells them apart from everybody else.</summary>
    public LevelWork Work => work;

    /// <summary>Whether they sit at another program, or work for somebody who does.</summary>
    public bool IsElsewhere => person != null;

    internal LevelPerson? Person => person;

    public IReadOnlyList<StableId> Selected
    {
        get;
        internal set;
    } = [];

    public string Name => name;

    public bool IsAgent => isAgent;

    public CanvasColor Color => CanvasColor.FromData(Rgb);

    internal uint Rgb
    {
        get;
        set;
    }

    /// <summary>For text on their colour.</summary>
    internal ThemeColor Ink
    {
        get;
        set;
    }

    /// <summary>Where the cursor is going, or null when they have not pointed at anything.</summary>
    public LevelPointer? Pointer
    {
        get;
        internal set;
    }

    internal long Version
    {
        get;
        set;
    }

    // Where the cursor was when it set out, and when that was.
    internal Vector3 From
    {
        get;
        set;
    }

    internal long Since
    {
        get;
        set;
    }

    /// <summary>Where the cursor is at a moment: fast at first and slower towards the end.</summary>
    public Vector3? PlaceAt(long now)
    {
        if (Pointer == null)
        {
            return null;
        }

        var left = 1 - Math.Clamp((now - Since) / (float)OthersHere.Glide, 0, 1);
        return left == 0 ? Pointer.Position : Vector3.Lerp(Pointer.Position, From, left * left * left);
    }

    /// <summary>How well the cursor can be seen, from 0 to 1.</summary>
    public float OpacityAt(long now)
    {
        return Pointer == null ? 0 : 1 - Math.Clamp((now - Pointer.Time - OthersHere.Rest) / (float)OthersHere.Fade, 0, 1);
    }
}
