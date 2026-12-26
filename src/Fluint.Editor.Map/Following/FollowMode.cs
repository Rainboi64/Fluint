//
// FollowMode.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Following;

/// <summary>A view goes along with something that moves, from behind, and the keyboard belongs to that when somebody has taken it over.</summary>
/// <remarks>
///     <para>
///         The person can look around it as always; when they have not for a moment and it drives on, the camera comes behind it again. It does not go through what
///         stands still. A flat view only goes along sideways.
///     </para>
///     <para>What is followed is in <see cref="MapState.Follow" />, so it goes on when this module is replaced. It changes nothing in the level.</para>
/// </remarks>
public sealed class FollowMode(MapController map, ILocalizationManager? texts)
{
    // How fast the camera does what it does: after so many seconds a third of the way is left.
    private const float TurnTime = 0.25f, BehindTime = 0.8f, HeightTime = 0.12f, WayBackTime = 0.4f, SpeedTime = 0.2f;

    // How long it takes to get there from where the camera was, and how long somebody who has looked around is left in peace.
    private const float Arrival = 0.6f, Peace = 2;

    // Slower than this, in m/s, nothing has a front.
    private const float Drives = 0.5f;

    // What turns faster than this, in radians per second, spins, and nobody wants to spin with it.
    private const float Spins = 6;

    // How far the camera stays away from a wall, and how wide it is.
    private const float WallGap = 0.2f, Wide = 0.15f;

    private const float LongestFrame = 0.1f;

    // What all the numbers below are about.
    private (LevelDocument Document, MotionId What, string View)? _of;
    private (LevelDocument Document, MotionId What)? _holds;
    private Key[]? _pressed;
    private readonly List<Key> _held = [];
    private static readonly Key[] Free = [.. Enum.GetValues<Key>().Distinct().Where(ILevelKeys.IsFree)];

    // What moves, where its middle is at rest, and how large it is.
    private Entity? _body;
    private Double3 _middle;
    private float _radius;
    private bool _isLone, _isFixed;

    // What a script moves or has made has no way from rest. So it is counted from where it was when the view came.
    private (int Number, Pose From)? _thing;

    // What a script wants of the camera, as it was carried out last.
    private MotionCamera? _wish;

    // The camera stands on a ball around the middle: at an angle that turns with the body, so high, and so far away.
    private Vector3 _point, _raw, _speed;
    private float _heading, _turned, _side, _up, _distance, _shown, _fastest, _sinceLook, _arrived;
    private float? _behind;
    private LevelCamera _from, _last;
    private (MotionId What, long Revision, string Keys) _keysOf = (default, -1, "");

    /// <summary>Presses the keys in the level, or null when no loaded module does.</summary>
    public ILevelKeys? Keys
    {
        get;
        set;
    }

    /// <summary>Knows which keys do something, or null when no loaded module does.</summary>
    public ILevelScripts? Scripts
    {
        get;
        set;
    }

    private MapFollow? Current => map.State.Follow is { IsOver: false } follow && follow.Document == map.Document ? follow : null;

    /// <summary>Whether a view goes along with something, or will when the level runs.</summary>
    public bool IsOn => Current != null;

    /// <summary>What a view goes along with, as a place that it looks at, or null.</summary>
    public Vector3? PointIn(string view)
    {
        return _of is { } of && of.View == view && Current != null ? _point : null;
    }

    /// <summary>Begins with the selection, or ends.</summary>
    public void Toggle()
    {
        if (Current is { } now)
        {
            Leave(now);
            return;
        }

        var document = map.Document;
        if (map.Session.Selection.Objects is not [var id, ..] || !document.Registry.TryGetEntity(id, out var entity))
        {
            map.Say(Text("nothing", "Select what the view should go along with."));
            return;
        }

        var members = MachineMembers.Of(document, entity);
        var what = new MotionId(document.IdOf(members.Parts[0]));
        map.State.GoAlong(document, what, SpaceView, Scripts?.KeysOf(document, what) != null);
        if (document.Motion.State == MotionState.Stopped)
        {
            map.Say(Text("later", "The view goes along with {0} as soon as the level plays.", document.NameOf(entity)));
        }
    }

    // Where one sees something go: the 3D view that somebody works in, or else the first one.
    private string SpaceView => map.State.DirectionOf(map.State.ActiveView) == LevelView.Perspective ? map.State.ActiveView : map.State.FindView(LevelViews.NameOf(LevelView.Perspective)) ?? map.State.ActiveView;

    /// <summary>First in every frame, after the level has moved: hands on the keys, and takes the camera along.</summary>
    /// <param name="input">Mouse and keyboard.</param>
    /// <param name="hasKeyboard">False while something else has the keyboard, such as a text field.</param>
    /// <param name="isBusy">Something is dragged, which gets Esc first.</param>
    /// <param name="time">Seconds since the last frame.</param>
    /// <returns>Whether the keys of this frame are not for the editor.</returns>
    internal bool Update(IInputManager input, bool hasKeyboard, bool isBusy, double time)
    {
        var isEscape = false;
        Obey();
        if (map.State.Follow is { } follow && IsThere(follow))
        {
            if (!follow.IsOver && follow.Before == null && map.Document.Motion.State != MotionState.Stopped)
            {
                follow = map.State.Follow = follow with
                {
                    Before = map.Session.Cameras.GetValueOrDefault(follow.View), Walk = map.State.Walks.TryGetValue(follow.View, out var walk) ? walk : null
                };
                map.State.Walks.Remove(follow.View);
            }

            if (follow is { IsOver: false, Before: not null })
            {
                isEscape = hasKeyboard && !isBusy && !map.IsDragging && !map.Transform.IsRunning && map.Keys.IsPressed(input, MapKeys.Cancel, true);
                if (isEscape || map.State.Walks.ContainsKey(follow.View) || !Go(follow, Math.Min((float)time, LongestFrame)))
                {
                    Leave(follow);
                }
            }
        }

        var now = Current is { Before: not null } current ? current : null;
        if (now == null)
        {
            _of = null;
        }

        var drives = now is { TakesKeys: true } && Keys != null && Hold(now, input, hasKeyboard);
        if (!drives)
        {
            LetGo();
        }

        // Esc in the middle of a drag is for that.
        map.Keys.IsDriving = drives && hasKeyboard;
        return isEscape || (map.Keys.IsDriving && !map.Keys.IsPressed(input, MapKeys.Cancel, true));
    }

    // A script can take something over, and say what the camera goes along with.
    private void Obey()
    {
        var (document, motion) = (map.Document, map.Document.Motion);
        _wish = motion.Camera == null ? null : _wish;
        if (Keys != null && motion.IsTakenByScript && motion.Taken is { } taken && _holds != (document, taken))
        {
            map.State.GoAlong(document, taken, Current?.View ?? SpaceView, true);
            (_holds, _pressed) = ((document, taken), null);
        }
        else if (Current == null && motion.Camera is { } wish && wish != _wish)
        {
            // Whoever leaves it is left in peace, until the script wants something else.
            _wish = wish;
            map.State.GoAlong(document, wish.What, SpaceView, false);
        }
    }

    // Whether there is still a reason to keep it. When the level has stopped, the view goes back.
    private bool IsThere(MapFollow follow)
    {
        if (follow.Document != map.Document || !map.State.Views.ContainsKey(follow.View))
        {
            map.State.Follow = null;
            return false;
        }

        if (follow.Document.Motion.State != MotionState.Stopped || (follow.Before == null && !follow.IsOver))
        {
            return true;
        }

        if (follow.Before is { } before && (!follow.IsOver || follow.Left == map.Session.Cameras.GetValueOrDefault(follow.View)))
        {
            map.Session.Cameras[follow.View] = before;
            if (follow.Walk is { } walk)
            {
                map.State.Walks[follow.View] = walk;
            }
        }

        map.State.Follow = null;
        return false;
    }

    private void Leave(MapFollow follow)
    {
        LetGo();
        map.State.Follow = follow.Before == null ? null : follow with { IsOver = true, TakesKeys = false, Left = map.Session.Cameras.GetValueOrDefault(follow.View) };
        if (follow.Walk is { } walk)
        {
            map.State.Walks.TryAdd(follow.View, walk);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The keys
    // ---------------------------------------------------------------------------------------------------------

    private bool Hold(MapFollow follow, IInputManager input, bool hasKeyboard)
    {
        var (document, motion) = (follow.Document, follow.Document.Motion);
        if (_holds != (document, follow.What))
        {
            LetGo();
        }
        else if (motion.Taken == null)
        {
            Leave(follow); // Somebody has given it back, for example a script that lets them get out.
            return false;
        }

        if (motion.Taken is { } other && other != follow.What && _holds != null)
        {
            _holds = null;
            map.State.Follow = follow with { TakesKeys = false };
            map.Say(Text("lost", "Somebody else has taken something over, so your keys are for the editor again."));
            return false;
        }

        if (motion.Taken != follow.What)
        {
            if (!Keys!.Take(document, follow.What))
            {
                return false;
            }

            _pressed = null;
        }

        _holds = (document, follow.What);
        _held.Clear();
        if (hasKeyboard && !input.IsCommandHeld())
        {
            foreach (var key in Free)
            {
                if (input.IsKeyHeld(key))
                {
                    _held.Add(key);
                }
            }
        }

        // Only when something has changed, so that what a program has planned for it stays.
        if (_pressed == null || !_held.SequenceEqual(_pressed))
        {
            _pressed = [.. _held];
            Keys!.Press(document, _pressed);
        }

        return true;
    }

    private void LetGo()
    {
        if (_holds is { } held && held.Document.Motion.Taken == held.What)
        {
            Keys?.LetGo(held.Document);
        }

        (_holds, _pressed) = (null, null);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The camera
    // ---------------------------------------------------------------------------------------------------------

    /// <returns>Whether it is still there.</returns>
    private bool Go(MapFollow follow, float time)
    {
        var camera = map.Session.Cameras.GetValueOrDefault(follow.View);
        var isFlat = map.State.DirectionOf(follow.View) != LevelView.Perspective;
        var target = TargetOf(follow);
        var isNew = _of != (follow.Document, target, follow.View);
        if (isNew && !Begin(follow))
        {
            return false;
        }

        if (WayOf(follow) is not { } way)
        {
            return false;
        }

        var at = way.Moved(_middle).ToVector3();
        if (isNew)
        {
            (_point, _raw, _speed, _of) = (at, at, Vector3.Zero, (follow.Document, target, follow.View));
        }

        if (isFlat)
        {
            var shift = isNew ? Vector3.Zero : at - _point;
            _point = at;
            map.Session.Cameras[follow.View] = camera with { Position = camera.Position + shift, Target = camera.Target + shift };
            return true;
        }

        var turned = Yaw(way);
        if (isNew)
        {
            Arrive(camera, turned);
        }
        else
        {
            if (camera != _last)
            {
                Look(camera);
            }

            if (follow.Document.Motion.Camera is { } wish && wish != _wish)
            {
                Stand(wish);
                (_from, _arrived) = (camera, 0);
            }

            Move(at, turned, time);
        }

        _last = Place(camera, time);
        map.Session.Cameras[follow.View] = _last;
        return true;
    }

    // A script can want the camera to look at something else than what hears the keys.
    private static MotionId TargetOf(MapFollow follow)
    {
        return follow.Document.Motion.Camera?.What ?? follow.What;
    }

    // What moves of it, and how large it is. The largest part says where front is: a wheel of a car would spin.
    private bool Begin(MapFollow follow)
    {
        var (document, motion, target) = (follow.Document, follow.Document.Motion, TargetOf(follow));
        map.Scene.Update(document);
        (_body, _thing, _isLone, _isFixed) = (null, null, true, false);
        IEnumerable<SceneObject> items;
        if (target.Object.IsNone)
        {
            items = map.Scene.Things.Where(item => item.Mover == target);
            if (motion.WayOf(target) == null)
            {
                items = Among((thing, _) => thing.Number == target.Thing);
            }
        }
        else
        {
            if (!document.Registry.TryGetEntity(target.Object, out var entity))
            {
                return false;
            }

            var members = MachineMembers.Of(document, entity);
            var parts = members.Parts.Select(motion.PartOf).OfType<MovingPart>().ToHashSet();
            _isFixed = members.Joints.Any(joint => document.Registry.TryGet<Joint>(joint, out var own) && own.Carries
                                                                                                     && (!document.Registry.TryGetEntity(own.On, out var on) || motion.PartOf(on) == null));
            var all = map.Scene.Objects.Where(item => item.HasGeometry && !item.IsHidden).Select(item => (Item: item, Part: motion.PartOf(item.Entity)))
                .Where(one => one.Part != null && parts.Contains(one.Part)).ToList();
            var largest = all.GroupBy(one => one.Part!).Select(group => (Part: group.Key, Box: BoxOf(group.Select(one => one.Item))!.Value)).OrderByDescending(one => VolumeOf(one.Box))
                .ThenBy(one => one.Part.Id).Select(one => one.Part).FirstOrDefault();
            // What goes where a script says points where the script turns it to.
            _isLone = members.Joints.Count == 0 && largest?.GoesEvenly != true;
            _body = largest?.Objects[0] ?? entity;
            var made = largest == null && motion.Things.Count > 0 ? Among((_, owner) => owner == entity) : [];
            items = largest != null ? all.Select(one => one.Item) : made.Count > 0 ? made : map.Scene.Objects.Where(item => item.Entity == entity);
        }

        if (WayOf(follow) is not { } way)
        {
            return false;
        }

        var box = BoxOf(items) ?? (_body is { } body ? document.BoundsOf(body) : null) ?? new LevelBounds(way.Shift.ToVector3() - new Vector3(0.5f), way.Shift.ToVector3() + new Vector3(0.5f));
        _middle = way.Back(box.Center);
        _radius = Math.Max(box.Size.Length() / 2, 0.3f);
        return true;

        // What a script has made, and the parts of a copy that move by themselves. The largest one leads.
        List<SceneObject> Among(Func<StageThing, Entity?, bool> isMeant)
        {
            var found = motion.Things.Zip(map.Scene.Things).Where(pair => !pair.First.IsOnlyLook && isMeant(pair.First, pair.First.Owner)).ToList();
            if (found.Count > 0)
            {
                var leader = found.OrderByDescending(pair => VolumeOf(pair.Second.DrawnBounds)).ThenBy(pair => pair.First.Number).First().First;
                (_thing, _isLone) = ((leader.Number, leader.Pose), leader.IsLoose);
            }

            return [.. found.Select(pair => pair.Second)];
        }

        static float VolumeOf(LevelBounds box)
        {
            return box.Size.X * box.Size.Y * box.Size.Z;
        }

        static LevelBounds? BoxOf(IEnumerable<SceneObject> items)
        {
            return items.Aggregate((LevelBounds?)null, (box, item) => LevelBounds.Union(box, item.DrawnBounds));
        }
    }

    // What stands still in the level can be looked at too.
    private RigidMotion? WayOf(MapFollow follow)
    {
        var (motion, target) = (follow.Document.Motion, TargetOf(follow));
        if (_thing is var (number, from))
        {
            return motion.Things.FirstOrDefault(thing => thing.Number == number) is { } thing ? RigidMotion.Of(thing.Pose).After(RigidMotion.Of(from).Back()) : null;
        }

        return target.Object.IsNone ? motion.WayOf(target)
            : _body is { } body && follow.Document.Registry.IsAlive(body) ? motion.PartOf(body)?.Motion ?? RigidMotion.None : null;
    }

    // How far it has turned around the upright axis, whatever else it does.
    private static float Yaw(RigidMotion way)
    {
        return (float)(2 * Math.Atan2(way.Y, way.W));
    }

    private static float Wrapped(float angle)
    {
        return MathF.IEEERemainder(angle, MathF.Tau);
    }

    // After so many seconds there is so much of the way done.
    private static float Part(float time, float takes)
    {
        return 1 - MathF.Exp(-time / takes);
    }

    private void Arrive(LevelCamera camera, float turned)
    {
        (_heading, _turned, _fastest, _behind, _sinceLook, _arrived, _from) = (turned, turned, 0, null, Peace, 0, camera);
        Around(camera.Position - _point);
        (_up, _distance) = (Math.Clamp(_up, 0.2f, 0.8f), Math.Clamp(_distance, _radius * 2.5f + 1, _radius * 5 + 2));
        if (map.Document.Motion.Camera is { } wish)
        {
            Stand(wish);
        }

        _shown = _distance;
    }

    // As a script says it.
    private void Stand(MotionCamera wish)
    {
        _wish = wish;
        _up = (float)Math.Clamp(Math.Atan2(wish.Height, wish.Distance), -1.5, 1.5);
        _distance = Math.Clamp((float)Math.Sqrt(wish.Distance * wish.Distance + wish.Height * wish.Height), _radius * 0.6f + 0.2f, 1000);
    }

    private void Around(Vector3 offset)
    {
        var length = Math.Max(offset.Length(), 0.01f);
        _side = MathF.Atan2(offset.X, offset.Z) - _heading;
        _up = MathF.Asin(Math.Clamp(offset.Y / length, -1, 1));
        _distance = length;
    }

    // Somebody has turned the view or come closer. In front of a wall the camera was closer than they had wanted.
    private void Look(LevelCamera camera)
    {
        var (wanted, shown) = (_distance, Math.Max(Vector3.Distance(_last.Position, _point), 0.01f));
        Around(camera.Position - _point);
        _distance = Math.Clamp(wanted * _distance / shown, _radius * 0.6f + 0.2f, 1000);
        (_sinceLook, _arrived) = (0, Arrival);
    }

    private void Move(Vector3 at, float turned, float time)
    {
        var moved = at - _raw;
        _raw = at;
        if (time <= 0)
        {
            return;
        }

        var turn = Wrapped(turned - _turned);
        _turned = turned;
        // What only falls and rolls has no front.
        var isSteady = !_isLone && Math.Abs(turn) < Spins * time;
        _heading += Wrapped((isSteady ? turned : _heading) - _heading) * Part(time, _wish is { } wish ? (float)wish.Soft : TurnTime);
        if (moved.Length() > 5 + _radius)
        {
            (_point, _speed) = (at, Vector3.Zero); // The time has jumped.
            return;
        }

        // Bumps move it in the picture, and not the whole picture.
        _point = at with { Y = _point.Y + (at.Y - _point.Y) * Part(time, HeightTime) };
        _speed += (moved / time - _speed) * Part(time, SpeedTime);
        var speed = new Vector2(_speed.X, _speed.Z).Length();
        _sinceLook += time;
        if (_isFixed || speed < Drives)
        {
            return;
        }

        // The front is where it goes when it is fastest, so nothing turns around when somebody backs up.
        if (_isLone || (speed > _fastest * 1.05f && Math.Abs(turn) < 0.5f * time))
        {
            (_fastest, _behind) = (speed, MathF.Atan2(-_speed.X, -_speed.Z) - _heading);
        }

        if (_behind is { } behind && _sinceLook >= Peace)
        {
            _side += Wrapped(behind - _side) * Part(time, _wish is { } own ? (float)own.Soft : BehindTime);
        }
    }

    private LevelCamera Place(LevelCamera camera, float time)
    {
        var (sin, cos) = MathF.SinCos(_heading + _side);
        var away = new Vector3(MathF.Cos(_up) * sin, MathF.Sin(_up), MathF.Cos(_up) * cos);
        var clear = ClearWay(away);
        // Never into a wall, not even for a moment, and slowly back.
        _shown = clear < _shown ? clear : _shown + (clear - _shown) * Part(time, WayBackTime);
        var there = camera with { Position = _point + away * _shown, Target = _point };
        _arrived = Math.Min(_arrived + time, Arrival);
        if (_arrived >= Arrival)
        {
            return there;
        }

        var part = _arrived / Arrival;
        part = part * part * (3 - 2 * part);
        return there with { Position = Vector3.Lerp(_from.Position, there.Position, part), Target = Vector3.Lerp(_from.Target, there.Target, part) };
    }

    private float ClearWay(Vector3 away)
    {
        var side = Vector3.Normalize(Vector3.Cross(away, Vector3.UnitY)) * Wide;
        var up = Vector3.Normalize(Vector3.Cross(side, away)) * Wide;
        var motion = map.Document.Motion;
        Span<MapRay> rays = [new(_point, away), new(_point + side, away), new(_point - side, away), new(_point + up, away), new(_point - up, away)];
        map.Scene.Update(map.Document);
        var clear = ScenePicker.Clear(map.Scene, rays, _distance + WallGap, item => item.Entity != _body && item.Mover == null && motion.PartOf(item.Entity) == null);
        return Math.Max(clear - WallGap, 0.1f);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What one sees of it
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What can be done, for the line at the bottom. Null when no view goes along with anything.</summary>
    public string? Hint => Current is not { Before: not null } follow ? null
        : follow.TakesKeys && KeysOf(follow) is { Length: > 0 } keys ? Text("hint.keys", "{0}: drive   Drag with the right button: look around   Scroll: closer   {1}: give the keys back", keys, map.Keys.NameOf(MapKeys.Cancel))
        : Text("hint", "Drag with the right button: look around   Scroll: closer   {0}: stop going along", map.Keys.NameOf(MapKeys.Cancel));

    // What a view shows that has the keyboard has to say so.
    internal void Draw(IMapPainter painter)
    {
        if (Current is not { Before: not null } follow || follow.View != painter.View.Id)
        {
            return;
        }

        var (name, leaves) = (NameOf(follow), map.Keys.NameOf(MapKeys.Cancel));
        var text = follow.TakesKeys ? string.Join("   ", ((string[])[name, KeysOf(follow), Text("sign.back", "{0} gives the keys back", leaves)]).Where(part => part.Length > 0))
            : Text("sign", "Going along with {0}   {1} ends it", name, leaves);
        painter.Label(new Vector2(painter.View.Size.X / 2, 50), text, ThemeColor.Accent);
    }

    private string KeysOf(MapFollow follow)
    {
        if ((_keysOf.What, _keysOf.Revision) != (follow.What, follow.Document.ContentRevision))
        {
            var keys = (Scripts?.KeysOf(follow.Document, follow.What) ?? []).Select(KeyNames.Of);
            _keysOf = (follow.What, follow.Document.ContentRevision, string.Join(" ", keys));
        }

        return _keysOf.Keys;
    }

    // As a click selects it: the outermost group.
    private static string NameOf(MapFollow follow)
    {
        var document = follow.Document;
        return document.Registry.TryGetEntity(follow.What.Object, out var entity) ? document.NameOf(PartChoice.Around(document, entity).Last())
            : document.Motion.Things.FirstOrDefault(thing => thing.FallsWith == follow.What.Thing)?.Name ?? "";
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text($"follow.{name}", english, values);
    }
}
