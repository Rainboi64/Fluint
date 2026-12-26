//
// ScriptDocument.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Scripts;

/// <summary>A script as it is drawn and saved. It never changes; an edit makes a new one. Nothing in it is checked: see <see cref="IScriptChecker" />.</summary>
public sealed record ScriptDocument
{
    public const double DefaultBeat = 1;

    public string About
    {
        get;
        init;
    } = "";

    /// <summary>Seconds between two beats.</summary>
    public double Beat
    {
        get;
        init;
    } = DefaultBeat;

    /// <summary>The cells, or null. Its layers follow from the variables that every cell has, so there are none in it here.</summary>
    public CellGridInfo? Grid
    {
        get;
        init;
    }

    /// <summary>
    ///     The name of the grid, or empty for one that only this script has. A grid with a name belongs to the level: when the level or
    ///     another script has brought it already, that one is used, and <see cref="Grid" /> only says what it is when nobody has. Without
    ///     <see cref="Grid" />, somebody else has to bring it.
    /// </summary>
    public string GridName
    {
        get;
        init;
    } = "";

    /// <summary>Whether it has cells.</summary>
    public bool HasGrid => Grid != null || GridName.Length > 0;

    /// <summary>Sorted by name, like all that follows.</summary>
    public ImmutableArray<ScriptVariable> Variables
    {
        get;
        init => field = [.. value.OrderBy(variable => variable.Name, StringComparer.Ordinal)];
    } = [];

    public ImmutableArray<ScriptFunction> Functions
    {
        get;
        init => field = [.. value.OrderBy(function => function.Name, StringComparer.Ordinal)];
    } = [];

    /// <summary>Those outside of functions first.</summary>
    public ImmutableArray<ScriptBox> Boxes
    {
        get;
        init => field = [.. value.OrderBy(box => box.In, StringComparer.Ordinal).ThenBy(box => box.Name, StringComparer.Ordinal)];
    } = [];

    /// <summary>Those outside of functions first.</summary>
    public ImmutableArray<ScriptNote> Notes
    {
        get;
        init => field = [.. value.OrderBy(note => note.In, StringComparer.Ordinal).ThenBy(note => note.Name, StringComparer.Ordinal)];
    } = [];
}

/// <summary>A comment: a frame with a text, behind the boxes. It changes nothing in what the script does.</summary>
/// <param name="Name">Unique among the comments and boxes of its function, or of those outside of functions.</param>
/// <param name="In">The function it belongs to, or empty.</param>
/// <param name="Text">What it says.</param>
/// <param name="Position">Its upper left corner on the drawing.</param>
/// <param name="Size">How large it is.</param>
public sealed record ScriptNote(string Name, string In, string Text, Vector2 Position, Vector2 Size);

/// <summary>Who has a variable of their own.</summary>
public enum ScriptPer
{
    /// <summary>One for the whole script.</summary>
    Script,

    /// <summary>One in every cell of the grid.</summary>
    Cell,

    /// <summary>One for every run of an event or a function.</summary>
    Run
}

/// <param name="Name">Unique in the script.</param>
/// <param name="Type">See <see cref="ScriptTypes" />.</param>
/// <param name="Per">Who has one.</param>
/// <param name="Default">What it starts with, as JSON, or null.</param>
public sealed record ScriptVariable(string Name, string Type, ScriptPer Per = ScriptPer.Script, string? Default = null)
{
    /// <summary>
    ///     Whether it belongs to the level and not to the script. All scripts of the level that have a shared variable of this name mean
    ///     the same one. The script brings it along when it is not there yet. See <see cref="ILevelScripts" /> for what happens when
    ///     several change it.
    /// </summary>
    public bool IsShared
    {
        get;
        init;
    }

    /// <summary>Whether it can be set from outside.</summary>
    public bool IsSetting
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }

    public string About
    {
        get;
        init;
    } = "";
}

/// <summary>A part of a script that can be called like a box.</summary>
/// <param name="Name">Unique in the script.</param>
/// <param name="Takes">What it gets, in the order of the pins.</param>
/// <param name="Gives">What it gives back.</param>
public sealed record ScriptFunction(string Name, ImmutableArray<ScriptPin> Takes, ImmutableArray<ScriptPin> Gives)
{
    public string About
    {
        get;
        init;
    } = "";
}

/// <param name="Name">Its name.</param>
/// <param name="Type">See <see cref="ScriptTypes" />.</param>
/// <param name="Default">For something it takes: what it is when nothing is said, as JSON. Null when that is needed.</param>
/// <param name="About">What it is.</param>
public sealed record ScriptPin(string Name, string Type, string? Default = null, string About = "");

/// <param name="Name">Unique among the boxes of its function, or of those outside of functions.</param>
/// <param name="In">The function it belongs to, or empty.</param>
/// <param name="Kind">What it is: see <see cref="ScriptKinds" />.</param>
/// <param name="Set">Typed values of inputs, as JSON.</param>
/// <param name="From">Wires into inputs, sorted by the input.</param>
/// <param name="Then">Where the white wires lead, sorted by the output.</param>
/// <param name="Position">Where it is on the drawing.</param>
public sealed record ScriptBox(string Name, string In, string Kind, PropertyMap Set, ImmutableArray<ScriptWire> From, ImmutableArray<ScriptStep> Then, Vector2 Position)
{
    /// <summary>Whether a box can have this name, or a variable or a function. A dot separates a box from its output and a stroke a function from its box, so neither may be in it.</summary>
    public static bool IsName(string name)
    {
        return name.Length is > 0 and <= 100 && name.All(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or ' ');
    }
}

/// <summary>A coloured wire, seen from where it ends.</summary>
/// <param name="Input">The input it leads to.</param>
/// <param name="Box">The box it comes from.</param>
/// <param name="Output">The output it comes from. Empty for the only one.</param>
public sealed record ScriptWire(string Input, string Box, string Output);

/// <summary>A white wire, seen from where it begins.</summary>
/// <param name="Output">Which of the white outputs. Empty for the only one.</param>
/// <param name="Box">What comes next.</param>
public sealed record ScriptStep(string Output, string Box);

/// <summary>The words for boxes that a script makes up itself.</summary>
public static class ScriptKinds
{
    public const string Get = "get:";
    public const string Set = "set:";
    public const string Increase = "increase:";
    public const string Call = "call:";

    /// <summary>Something of the level or the prefab that somebody has pointed at. It is kept by its id, so another name does not matter.</summary>
    public const string Item = "points-at";

    /// <summary>What a property of an item is, by the name of the property: <c>get-property:motor.speed</c>. See <see cref="Properties.IItemProperties" />.</summary>
    public const string GetProperty = "get-property:";

    /// <summary>Sets a property of an item.</summary>
    public const string SetProperty = "set-property:";

    /// <summary>The name of the property that a box reads or sets, or null.</summary>
    public static string? PropertyOf(string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return kind.StartsWith(GetProperty, StringComparison.Ordinal) ? kind[GetProperty.Length..] : kind.StartsWith(SetProperty, StringComparison.Ordinal) ? kind[SetProperty.Length..] : null;
    }

    /// <summary>Where a function begins.</summary>
    public const string Function = "function";

    /// <summary>Where a function gives something back.</summary>
    public const string Return = "return";

    /// <summary>Where a surface begins: see <see cref="ScriptSurfaces" />.</summary>
    public const string Point = "point";

    /// <summary>What a surface looks like, which is the end of it.</summary>
    public const string Surface = "surface";

    /// <summary>The name of the variable that a box reads or changes, or null.</summary>
    public static string? VariableOf(string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return new[] { Get, Set, Increase }.FirstOrDefault(start => kind.StartsWith(start, StringComparison.Ordinal)) is { } found ? kind[found.Length..] : null;
    }
}

/// <summary>Where the scripts of a project are.</summary>
public static class ScriptFiles
{
    public const string Folder = "scripts";

    public const string Extension = ".script";

    public static bool IsScript(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path for a name that somebody typed: <c>life</c> is <c>scripts/life.script</c>. An old flow stays what it is, so that whoever looks for it can say what to do with it.</summary>
    public static string PathFor(string name)
    {
        name = name.Trim();
        if (OldFlowFiles.IsFlow(name))
        {
            return OldFlowFiles.PathFor(name);
        }

        return (name.Contains('/') ? "" : $"{Folder}/") + name + (IsScript(name) ? "" : Extension);
    }

    /// <summary>What <see cref="PathFor" /> makes the path of: <c>life</c> for <c>scripts/life.script</c>, and the path itself for one that is somewhere else.</summary>
    public static string NameOf(string path)
    {
        var isInFolder = path.StartsWith(Folder + "/", StringComparison.Ordinal) && path.LastIndexOf('/') == Folder.Length && path.EndsWith(Extension, StringComparison.Ordinal);
        return isInFolder ? path[(Folder.Length + 1)..^Extension.Length] : path;
    }

    /// <summary>A short name for a heading: <c>life</c>, wherever it is.</summary>
    public static string TitleOf(string path)
    {
        return Path.GetFileNameWithoutExtension(path);
    }

    public static IEnumerable<FileEntry> In(IVirtualFileSystem project, string folder = Folder)
    {
        return project.List(folder).SelectMany(entry => entry.IsFolder ? In(project, entry.Path) : IsScript(entry.Name) ? [entry] : []);
    }

    /// <summary>A function of another script: <c>scripts/shapes.script:Arch</c>.</summary>
    public static bool IsFunctionElsewhere(string kind, out string path, out string function)
    {
        var end = kind.IndexOf(Extension + ":", StringComparison.OrdinalIgnoreCase);
        (path, function) = end < 0 ? ("", "") : (kind[..(end + Extension.Length)], kind[(end + Extension.Length + 1)..]);
        return end > 0;
    }
}

/// <summary>The form of a <c>.script</c> file. Replace it to keep scripts in another way.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptFormat : IModule
{
    /// <param name="path">For the messages.</param>
    /// <param name="content">The file.</param>
    /// <exception cref="LevelEditException">It is no script or is damaged; says in which line.</exception>
    ScriptDocument Read(string path, byte[] content);

    /// <summary>The same script always gives the same bytes.</summary>
    byte[] Write(ScriptDocument script);
}
