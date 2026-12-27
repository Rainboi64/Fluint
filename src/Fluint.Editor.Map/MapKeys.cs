//
// MapKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     The keys of the map editor. Every action has a name such as <c>map.undo</c>, and the keys for it are in the program's
///     settings file for key bindings, where a person can change them. Nothing else in this module names a key for an action.
/// </summary>
/// <remarks>
///     <para>
///         The keys written here are only the defaults: they are added to the file the first time. An action with empty
///         combinations in the file has no key.
///     </para>
///     <para>
///         Some defaults have changed since the first version. A file from before that is recognised by having none of the
///         newer actions; in such a file, and only once, keys that are still the old defaults become the new ones. Keys that
///         a person chose are left alone.
///     </para>
///     <para>
///         Left and right keys are the same, and so are Ctrl and Cmd: a combination with either of them works with both. That is
///         what people expect who use a Mac today and Windows tomorrow.
///     </para>
/// </remarks>
public sealed class MapKeys : IWheelKeys
{
    public const string New = "map.file.new", Open = "map.file.open", Save = "map.file.save", SaveAs = "map.file.save_as",
        Export = "map.file.export", NewPrefab = "map.file.new_prefab", SaveAsPrefab = "map.file.save_as_prefab", Back = "map.file.back", Download = "map.file.download";

    /// <summary>While the start screen is shown: an empty level, and choosing what to open.</summary>
    public const string StartNew = "map.start.new", StartOpen = "map.start.open";

    /// <summary>Opens the box to search and run everything, or closes it.</summary>
    public const string Commander = "map.commander";

    /// <summary>While it is held, or after a tap, the wheel is open with what fits. The same key flies down, but only with the right mouse button.</summary>
    public const string Wheel = "map.wheel";

    /// <summary>Shows what every key does now: until the next key after a tap, or for as long as it is held.</summary>
    public const string KeyMap = "map.keys";

    /// <summary>Opens a panel or closes it, and shows it as long as the keys are held. See <see cref="Ui.PanelKeys" />.</summary>
    public const string Objects = "map.panel.objects", Details = "map.panel.details", Files = "map.panel.files", Script = "map.panel.script", Chat = "map.panel.chat";

    /// <summary>Hides all panels that are not views, or brings them back.</summary>
    public const string OnlyViews = "map.panel.only_views";

    /// <summary>The next arrangement of the panels, and after the last the first.</summary>
    public const string NextWorkspace = "map.panel.next_workspace";

    public const string MakePrefab = "map.make_prefab", OpenPrefab = "map.open_prefab", DetachCopy = "map.detach_copy",
        MakePlain = "map.make_plain";

    public const string Undo = "map.undo", Redo = "map.redo", Cut = "map.cut", Copy = "map.copy", Paste = "map.paste", Duplicate = "map.duplicate", Delete = "map.delete",
        SelectAll = "map.select_all", SelectNothing = "map.select_nothing", Group = "map.group", Ungroup = "map.ungroup",
        Hide = "map.hide", ShowAll = "map.show_all";

    public const string Frame = "map.show_selection", Maximise = "map.one_view", GridSmaller = "map.grid.smaller",
        GridLarger = "map.grid.larger", Snap = "map.grid.snap", SnapObjects = "map.snap_objects",
        Guides = "map.guides", DeleteGuides = "map.guides.delete", Dimensions = "map.dimensions";

    /// <summary>The view under the mouse gets the next look in the list.</summary>
    public const string NextLook = "map.look.next";

    /// <summary>The view under the mouse is cut open, or whole again; and it is cut along the face under the mouse. See <see cref="SectionChoice" />.</summary>
    public const string Section = "map.section", SectionFace = "map.section.face";

    /// <summary>The selection follows the mouse until a click. See <see cref="KeyTransform" />.</summary>
    public const string Move = "map.move", Rotate = "map.rotate", Scale = "map.scale";

    /// <summary>What the arrows around the selection in the 3D view do.</summary>
    public const string ArrowsMove = "map.arrows.move", ArrowsRotate = "map.arrows.rotate", ArrowsResize = "map.arrows.resize";

    /// <summary>While the selection follows the mouse: along or around this axis only.</summary>
    public const string AxisX = "map.axis.x", AxisY = "map.axis.y", AxisZ = "map.axis.z";

    /// <summary>While a block is drawn, pulled or just built: scrolling and digits say how many corners it has. Once more: back.</summary>
    public const string Counts = "map.counts";

    public const string NudgeLeft = "map.nudge.left", NudgeRight = "map.nudge.right", NudgeUp = "map.nudge.up",
        NudgeDown = "map.nudge.down", NudgeCloser = "map.nudge.closer", NudgeAway = "map.nudge.away";

    public const string FlyForward = "map.fly.forward", FlyBack = "map.fly.back", FlyLeft = "map.fly.left", FlyRight = "map.fly.right",
        FlyUp = "map.fly.up", FlyDown = "map.fly.down";

    /// <summary>One shape of several blocks: the tool, with what it did last, and the three things that it can do.</summary>
    public const string Combine = "map.tool.combine", Join = "map.join", Overlap = "map.overlap", Subtract = "map.subtract";

    /// <summary>In and out of walking through the 3D view. Meanwhile <see cref="FlyForward" /> and the like move without a mouse button, and these go up and down.</summary>
    public const string Walk = "map.walk", WalkUp = "map.walk.up", WalkDown = "map.walk.down";

    /// <summary>The view goes along with the selection while the level runs, or no more.</summary>
    public const string Follow = "map.follow";

    /// <summary>Done; and stop, put it back or throw it away.</summary>
    public const string Build = "map.build", Cancel = "map.cancel";

    /// <summary>In and out of working on the corners, edges and faces of one block, and which of these.</summary>
    public const string EditMode = "map.edit_mode", Corners = "map.edit.corners", Edges = "map.edit.edges", Faces = "map.edit.faces";

    /// <summary>In Edit mode: the picked faces follow the mouse outwards, or get a smaller face inside.</summary>
    public const string Extrude = "map.edit.extrude", Inset = "map.edit.inset";

    /// <summary>The picked edges, those around the picked faces, or all of a block become round, as much as the mouse says.</summary>
    public const string Round = "map.edit.round";

    private static readonly (string Action, Key[] Main, Key[] Second)[] Defaults =
    [
        (New, [Key.LeftControl, Key.N], []), (Open, [Key.LeftControl, Key.O], []), (Save, [Key.LeftControl, Key.S], []),
        (SaveAs, [Key.LeftControl, Key.LeftShift, Key.S], []), (Export, [Key.LeftControl, Key.E], []),
        (StartNew, [Key.N], []), (StartOpen, [Key.O], []),
        (Commander, [Key.LeftControl, Key.K], []), (Wheel, [Key.Q], []), (KeyMap, [Key.Slash], []),
        (Objects, [Key.LeftControl, Key.D1], []), (Details, [Key.LeftControl, Key.D2], []), (Files, [Key.LeftControl, Key.D3], []),
        (Script, [Key.LeftControl, Key.D4], []), (Chat, [Key.LeftControl, Key.D5], []), (OnlyViews, [Key.LeftControl, Key.D0], []),
        (NextWorkspace, [Key.LeftControl, Key.D9], []),
        // No keys, but a person can give them some.
        (NewPrefab, [], []), (SaveAsPrefab, [], []), (Back, [], []), (Download, [], []), (MakePrefab, [], []), (OpenPrefab, [], []), (DetachCopy, [], []),
        (MakePlain, [], []), (SnapObjects, [], []), (Guides, [], []), (DeleteGuides, [], []), (Dimensions, [], []),
        (Combine, [Key.LeftControl, Key.J], []), (Join, [], []), (Overlap, [], []), (Subtract, [], []),
        (Undo, [Key.LeftControl, Key.Z], []), (Redo, [Key.LeftControl, Key.LeftShift, Key.Z], [Key.LeftControl, Key.Y]),
        (Cut, [Key.LeftControl, Key.X], []), (Copy, [Key.LeftControl, Key.C], []), (Paste, [Key.LeftControl, Key.V], []),
        (Duplicate, [Key.LeftControl, Key.D], [Key.LeftShift, Key.D]), (Delete, [Key.Delete], [Key.X]),
        (SelectAll, [Key.LeftControl, Key.A], []), (SelectNothing, [Key.Escape], []),
        (Group, [Key.LeftControl, Key.G], []), (Ungroup, [Key.LeftControl, Key.LeftShift, Key.G], []),
        (Hide, [Key.H], []), (ShowAll, [Key.LeftAlt, Key.H], []),
        (Frame, [Key.F], []), (Follow, [Key.LeftShift, Key.F], []), (Maximise, [Key.Space], []), (NextLook, [Key.L], []),
        (Section, [Key.C], []), (SectionFace, [Key.LeftShift, Key.C], []),
        (GridSmaller, [Key.LeftBracket], []), (GridLarger, [Key.RightBracket], []), (Snap, [Key.LeftShift, Key.Tab], []),
        (Move, [Key.G], []), (Rotate, [Key.R], []), (Scale, [Key.S], []),
        (ArrowsMove, [Key.LeftShift, Key.G], []), (ArrowsRotate, [Key.LeftShift, Key.R], []), (ArrowsResize, [Key.LeftShift, Key.S], []),
        (AxisX, [Key.X], []), (AxisY, [Key.Y], []), (AxisZ, [Key.Z], []), (Counts, [Key.N], []),
        (NudgeLeft, [Key.Left], []), (NudgeRight, [Key.Right], []), (NudgeUp, [Key.Up], []), (NudgeDown, [Key.Down], []),
        (NudgeCloser, [Key.PageUp], []), (NudgeAway, [Key.PageDown], []),
        (FlyForward, [Key.W], []), (FlyBack, [Key.S], []), (FlyLeft, [Key.A], []), (FlyRight, [Key.D], []),
        (FlyUp, [Key.E], []), (FlyDown, [Key.Q], []),
        (Walk, [Key.GraveAccent], []), (WalkUp, [Key.Space], []), (WalkDown, [Key.LeftShift], []),
        (Build, [Key.Enter], [Key.KeyPadEnter]), (Cancel, [Key.Escape], []), (EditMode, [Key.Tab], []),
        (Corners, [Key.D1], []), (Edges, [Key.D2], []), (Faces, [Key.D3], []),
        (Extrude, [Key.E], []), (Inset, [Key.I], []), (Round, [Key.O], [Key.LeftControl, Key.B])
    ];

    /// <summary>What the keys were before G, R and S moved, turned and scaled.</summary>
    private static readonly (string Action, Key[] Main, Key[] Second)[] OldDefaults =
    [
        (Duplicate, [Key.LeftControl, Key.D], []), (Delete, [Key.Delete], [Key.Backspace]),
        (ShowAll, [Key.LeftShift, Key.H], []), (Snap, [Key.G], [])
    ];

    // The letter of a slice on the wheel.
    private const string LetterOfSlice = "wheel.";

    // What moves somebody who walks.
    private static readonly string[] WalkActions = [FlyForward, FlyBack, FlyLeft, FlyRight, WalkUp];

    private readonly Dictionary<string, Binding> _actions = [];
    private readonly IBindingsManager? _manager;

    // Those that the person has set, by the id of the slice. Null for a slice that keeps its own.
    private readonly Dictionary<string, Key?> _letters = new(StringComparer.Ordinal);
    private bool _hasNewLetters;

    /// <param name="manager">Where the settings are, or null for the defaults alone.</param>
    public MapKeys(IBindingsManager? manager = null)
    {
        _manager = manager;
        ReplaceOldDefaults();
        Define(Defaults);
    }

    /// <summary>Whether the keys for moving do that now, and nothing else. With Cmd, Ctrl or Alt they still mean what they always do.</summary>
    public bool IsWalking
    {
        get;
        set;
    }

    /// <summary>Whether the keyboard belongs to something in the level now, see <see cref="Following.FollowMode" />. Then only Esc and what has Cmd or Ctrl still mean something here.</summary>
    public bool IsDriving
    {
        get;
        set;
    }

    private bool IsForLevel(string action, Key[]? keys)
    {
        return IsDriving && action != Cancel && keys != null && !Array.Exists(keys, IsCommand);
    }

    /// <summary>What the key that most shortcuts begin with is called on this computer.</summary>
    public static string Command => CommandKey.Name;

    /// <summary>The keys that a tool should use: those of the editor it runs in.</summary>
    public static MapKeys Of(IMapContext context)
    {
        return context is MapController map ? map.Keys : new MapKeys();
    }

    /// <summary>The action that chooses a tool.</summary>
    public static string ToolAction(string tool)
    {
        return $"map.tool.{tool}";
    }

    /// <summary>The action that takes the tool of a group that was used last.</summary>
    public static string GroupAction(string group)
    {
        return $"map.tools.{group}";
    }

    /// <summary>Gives tools and their groups their default keys, for those that are new. A module can bring one while the program runs.</summary>
    public void DefineTools(IEnumerable<IMapTool> tools)
    {
        Define(tools.Where(tool => !_actions.ContainsKey(ToolAction(tool.Id)))
            .Select(tool => (ToolAction(tool.Id), tool.Shortcut == Key.Unknown ? [] : (Key[])[tool.Shortcut], (Key[])[])).ToList());
        Define(tools.Select(tool => tool.Group).OfType<ToolGroup>().DistinctBy(group => group.Id).Where(group => !_actions.ContainsKey(GroupAction(group.Id)))
            .Select(group => (GroupAction(group.Id), group.Shortcut == Key.Unknown ? [] : (Key[])[group.Shortcut], (Key[])[])).ToList());
    }

    KeyStroke? IWheelKeys.WheelKey => CombinationsOf(Wheel).FirstOrDefault() is { } keys ? KeyStroke.Of(keys) : null;

    IReadOnlyList<KeyStroke> IWheelKeys.KeysOf(string action)
    {
        return WorkingOf(action);
    }

    /// <summary>The letter of a slice while the wheel is open. It is among the bindings under <c>wheel.</c> and the id of the slice, so a person can change it like any other key.</summary>
    public Key LetterOf(WheelSlice slice)
    {
        ArgumentNullException.ThrowIfNull(slice);
        if (!_letters.TryGetValue(slice.Id, out var letter))
        {
            var action = LetterOfSlice + slice.Id;
            var binding = _manager?.GetBinding(action);
            // Values such as a material come and go with the project. They are not written into the file, but who writes one there by hand gets it.
            if (binding == null && _manager != null && (slice.IsSet == null || slice.Behind == null))
            {
                _manager.LoadBinding(new Binding { Tag = action, MainCombination = slice.Letter == Key.Unknown ? [] : [slice.Letter], SecondaryCombination = [] });
                _hasNewLetters = true;
            }

            _letters[slice.Id] = letter = binding == null ? null : binding.MainCombination is [var key, ..] ? key : Key.Unknown;
        }

        return letter ?? slice.Letter;
    }

    /// <summary>Writes the letters that are new into the file, so that somebody who wants others finds them there by name. Once in a while, and not for each of them.</summary>
    public void KeepLetters()
    {
        if (_hasNewLetters)
        {
            _hasNewLetters = false;
            WriteFile();
        }
    }

    /// <summary>Whether the keys of an action went down in this frame.</summary>
    /// <param name="input">Keys that somebody used already do not count.</param>
    /// <param name="action">One of the names in this class.</param>
    /// <param name="anyModifiers">True when Shift, Alt and the like may be down as well, as for Esc in the middle of a drag.</param>
    public bool IsPressed(InputFrame input, string action, bool anyModifiers = false)
    {
        return input.KeyboardAvailable && IsPressed(input.Raw, action, anyModifiers);
    }

    /// <inheritdoc cref="IsPressed(InputFrame,string,bool)" />
    public bool IsPressed(IInputManager input, string action, bool anyModifiers = false)
    {
        return _actions.TryGetValue(action, out var binding)
               && ((!IsForLevel(action, binding.MainCombination) && IsPressed(input, binding.MainCombination, anyModifiers))
                   || (!IsForLevel(action, binding.SecondaryCombination) && IsPressed(input, binding.SecondaryCombination, anyModifiers)));
    }

    // Every shortcut asks this on every frame, and almost always the answer is no. So it allocates nothing.
    private bool IsPressed(IInputManager input, Key[]? keys, bool anyModifiers)
    {
        var isNew = false;
        foreach (var key in keys ?? [])
        {
            if (Chord.IsModifier(key))
            {
                continue;
            }

            if (!IsDown(input, key))
            {
                return false;
            }

            isNew |= input.IsKeyJustPressed(key) || (key == Key.Delete && input.IsKeyJustPressed(Key.Backspace));
        }

        return isNew && ModifiersFit(input, keys!, anyModifiers) && !(IsWalking && IsForWalking(keys!));
    }

    private bool IsForWalking(Key[] keys)
    {
        return !keys.Any(key => IsCommand(key) || IsAlt(key))
               && WalkActions.Any(action => CombinationsOf(action).Any(walks => walks.Any(key => !Chord.IsModifier(key) && keys.Contains(key))));
    }

    /// <summary>Whether the keys of an action are down.</summary>
    public bool IsHeld(IInputManager input, string action)
    {
        return _actions.TryGetValue(action, out var binding) && ((!IsForLevel(action, binding.MainCombination) && IsHeld(input, binding.MainCombination))
                                                                 || (!IsForLevel(action, binding.SecondaryCombination) && IsHeld(input, binding.SecondaryCombination)));
    }

    private static bool IsHeld(IInputManager input, Key[]? keys)
    {
        foreach (var key in keys ?? [])
        {
            if (!Chord.IsModifier(key) && !IsDown(input, key))
            {
                return false;
            }
        }

        return keys is { Length: > 0 } && ModifiersFit(input, keys, true);
    }

    /// <summary>Whether the keys of an action also work while text is typed: with Cmd or Ctrl they write nothing.</summary>
    public bool WorksInText(string action)
    {
        return CombinationsOf(action).All(keys => keys.Any(IsCommand));
    }

    /// <summary>The first combination of an action as a person reads it, for example "Cmd+Z". Empty when it has none.</summary>
    public string NameOf(string action)
    {
        return CombinationsOf(action).FirstOrDefault() is { } keys ? NameOf(keys) : "";
    }

    /// <summary>All that is known, by name.</summary>
    internal IEnumerable<string> Actions => _actions.Keys;

    /// <summary>The combinations that do an action at this moment: not those that belong to somebody who drives or walks.</summary>
    public IReadOnlyList<KeyStroke> WorkingOf(string action)
    {
        // Those that walk do that, whoever else would like to have them.
        var isWalk = IsWalking && (WalkActions.Contains(action) || action == WalkDown);
        return [.. CombinationsOf(action).Where(keys => !IsForLevel(action, keys) && (isWalk || !IsWalking || !IsForWalking(keys))).SelectMany(StrokesOf)];
    }

    // Delete is also what other keyboards call Backspace, see IsDown.
    private static IEnumerable<KeyStroke> StrokesOf(Key[] keys)
    {
        yield return KeyStroke.Of(keys);
        if (keys.Contains(Key.Delete))
        {
            yield return KeyStroke.Of([.. keys.Select(key => key == Key.Delete ? Key.Backspace : key)]);
        }
    }

    private static string NameOf(Key[] keys)
    {
        return KeyStroke.Of(keys).Name;
    }

    /// <summary>The action that chooses what is picked in Edit mode.</summary>
    public static string KindAction(ElementKind kind)
    {
        return kind switch
        {
            ElementKind.Corners => Corners,
            ElementKind.Edges => Edges,
            _ => Faces
        };
    }

    /// <summary>The action that chooses what the arrows in the 3D view do.</summary>
    public static string ArrowsAction(MapGizmo gizmo)
    {
        return gizmo switch
        {
            MapGizmo.Move => ArrowsMove,
            MapGizmo.Rotate => ArrowsRotate,
            _ => ArrowsResize
        };
    }

    /// <summary>A text for a tooltip with the keys behind it: "Undo (Cmd+Z)".</summary>
    public string Describe(string text, string action)
    {
        return NameOf(action) is { Length: > 0 } keys ? $"{text} ({keys})" : text;
    }

    private void ReplaceOldDefaults()
    {
        if (_manager == null || _manager.GetBinding(Move) != null)
        {
            return;
        }

        foreach (var (action, main, second) in OldDefaults)
        {
            if (_manager.GetBinding(action) is { } binding && (binding.MainCombination ?? []).SequenceEqual(main)
                                                           && (binding.SecondaryCombination ?? []).SequenceEqual(second))
            {
                (_, binding.MainCombination, binding.SecondaryCombination) = Defaults.First(known => known.Action == action);
            }
        }
    }

    private void Define(IReadOnlyCollection<(string Action, Key[] Main, Key[] Second)> defaults)
    {
        var isNew = false;
        foreach (var (action, main, second) in defaults)
        {
            var binding = _manager?.GetBinding(action);
            if (binding == null)
            {
                binding = new Binding { Tag = action, MainCombination = main, SecondaryCombination = second };
                _manager?.LoadBinding(binding);
                isNew = true;
            }

            _actions[action] = binding;
        }

        if (isNew)
        {
            WriteFile();
        }
    }

    // Into the file, so that a person who wants other keys finds them there by name.
    private void WriteFile()
    {
        try
        {
            _manager?.SaveCurrentCollection("default");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A program folder that cannot be written to: the defaults work all the same.
        }
    }

    internal IEnumerable<Key[]> CombinationsOf(string action)
    {
        if (!_actions.TryGetValue(action, out var binding))
        {
            return [];
        }

        return ((Key[]?[])[binding.MainCombination, binding.SecondaryCombination]).Where(keys => keys is { Length: > 0 })!;
    }

    // What a Mac keyboard calls "delete" is Backspace to every other one, so that key does what Delete does.
    private static bool IsDown(IInputManager input, Key key)
    {
        return input.IsKeyHeld(key) || (key == Key.Delete && input.IsKeyHeld(Key.Backspace));
    }

    private static bool ModifiersFit(IInputManager input, Key[] keys, bool more)
    {
        return Fits(keys.Any(IsCommand), input.IsCommandHeld()) && Fits(keys.Any(IsShift), input.IsShiftHeld())
                                                                && Fits(keys.Any(IsAlt), input.IsAltHeld());

        bool Fits(bool isWanted, bool isHeld)
        {
            return isWanted == isHeld || (more && isHeld);
        }
    }

    private static bool IsCommand(Key key)
    {
        return key is Key.LeftControl or Key.RightControl or Key.LeftSuper or Key.RightSuper;
    }

    private static bool IsShift(Key key)
    {
        return key is Key.LeftShift or Key.RightShift;
    }

    private static bool IsAlt(Key key)
    {
        return key is Key.LeftAlt or Key.RightAlt;
    }
}
