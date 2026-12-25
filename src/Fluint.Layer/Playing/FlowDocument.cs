//
// FlowDocument.cs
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
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Playing;

/// <summary>A flow as it is drawn and saved: boxes and the wires between them. It never changes; an edit makes a new one.</summary>
public sealed record FlowDocument
{
    public const double DefaultBeat = 1;

    /// <summary>What it does, for whoever uses it as a box.</summary>
    public string About
    {
        get;
        init;
    } = "";

    /// <summary>
    ///     What it grows from, for a flow that makes a living object. Empty when it does not say so; then it is offered for points,
    ///     and nothing else is refused.
    /// </summary>
    public ImmutableArray<StrokeKind> Takes
    {
        get;
        init => field = value.IsDefault ? [] : [.. value.Distinct().Order()];
    } = [];

    /// <summary>The time between two beats of the clock that boxes share, in seconds.</summary>
    public double Beat
    {
        get;
        init;
    } = DefaultBeat;

    /// <summary>The grid, or null. A flow inside a box uses the grid and the beat of the outermost one.</summary>
    public CellGridInfo? Grid
    {
        get;
        init;
    }

    /// <summary>What can be set from outside, with the defaults. A box in the flow uses it by writing <c>"$name"</c> as its setting.</summary>
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>Sorted by name.</summary>
    public ImmutableArray<FlowBox> Boxes
    {
        get;
        init => field = [.. value.OrderBy(box => box.Name, StringComparer.Ordinal)];
    } = [];

    public FlowBox? Find(string name)
    {
        return Boxes.FirstOrDefault(box => box.Name == name);
    }
}

/// <summary>A box in a flow.</summary>
/// <param name="Name">Unique in the flow.</param>
/// <param name="Node">
///     What is inside: the name of a <see cref="FlowNodeAttribute" />, or the path of another flow such as
///     <c>flows/spread.flow</c>. From outside there is no difference.
/// </param>
/// <param name="Settings">Those that are not the default.</param>
/// <param name="Position">Where it is on the drawing.</param>
/// <param name="Wires">Where its outputs lead to.</param>
public sealed record FlowBox(string Name, string Node, PropertyMap Settings, Vector2 Position, ImmutableArray<FlowWire> Wires)
{
    /// <summary>Whether it holds other boxes and not C#.</summary>
    public bool IsFlow => FlowFiles.IsFlow(Node);
}

/// <summary>A wire, seen from the box it starts at.</summary>
/// <param name="Port">The output it starts at.</param>
/// <param name="To">The name of the box it leads to.</param>
/// <param name="ToPort">The input it leads to.</param>
public sealed record FlowWire(string Port, string To, string ToPort);

/// <summary>Where the flows of a project are.</summary>
public static class FlowFiles
{
    public const string Folder = "flows";

    public const string Extension = ".flow";

    /// <summary>
    ///     The node that lets things into a flow that is used as a box. The name of the box that holds it is the name of the port.
    /// </summary>
    public const string InputNode = "input";

    /// <summary>The same for things that go out.</summary>
    public const string OutputNode = "output";

    /// <summary>
    ///     Whether a box can have this name. A dot separates the box from the port, a stroke a box from what is inside, and
    ///     neither may be in a name.
    /// </summary>
    public static bool IsBoxName(string name)
    {
        return name.Length is > 0 and <= 100 && name.All(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or ' ');
    }

    public static bool IsFlow(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path for a name that somebody typed: <c>life</c> is <c>flows/life.flow</c>.</summary>
    public static string PathFor(string name)
    {
        name = name.Trim();
        return (name.Contains('/') ? "" : $"{Folder}/") + name + (IsFlow(name) ? "" : Extension);
    }

    /// <summary>Whether a living thing can grow from this file: a flow, or a script.</summary>
    public static bool CanGrow(string path)
    {
        return IsFlow(path) || ScriptFiles.IsScript(path);
    }

    /// <summary>The same for something that grows: <c>tree.script</c> is <c>scripts/tree.script</c>, and <c>tree</c> is a flow.</summary>
    public static string GrowPathFor(string name)
    {
        return ScriptFiles.IsScript(name.Trim()) ? ScriptFiles.PathFor(name) : PathFor(name);
    }

    /// <summary>A short name for a flow: <c>life</c>.</summary>
    public static string NameOf(string path)
    {
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>The flows in their folder and in what is in it.</summary>
    public static IEnumerable<FileEntry> In(IVirtualFileSystem project, string folder = Folder)
    {
        return project.List(folder).SelectMany(entry => entry.IsFolder ? In(project, entry.Path) : IsFlow(entry.Name) ? [entry] : []);
    }
}

/// <summary>The form of a <c>.flow</c> file. Replace it to keep flows in another way.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IFlowFormat : IModule
{
    /// <param name="path">For the messages.</param>
    /// <param name="content">The file.</param>
    /// <exception cref="LevelEditException">It is no flow or is damaged; says in which line.</exception>
    FlowDocument Read(string path, byte[] content);

    /// <summary>The same flow always gives the same bytes.</summary>
    byte[] Write(FlowDocument flow);
}
