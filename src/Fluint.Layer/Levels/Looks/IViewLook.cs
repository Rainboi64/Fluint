//
// IViewLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Map;

namespace Fluint.Layer.Levels.Looks;

/// <summary>How a view of the map editor draws the level: with materials, as lines, see-through. Every class that implements this is found by the module scan and can be chosen in every view.</summary>
/// <remarks>
///     <para>
///         <see cref="Draw" /> says which passes make the picture, and the editor carries them out afterwards. So it is quick, never talks
///         to the graphics card, and when it fails nothing has been drawn: the view shows <see cref="ViewLooks.Plain" /> and says why.
///     </para>
///     <para>
///         It is only called when the picture has to be drawn again, once for the level, and once more for the group or block that the
///         person is inside of, over the faded rest. It must not remember anything about a view: several views can have the same look.
///     </para>
///     <para>
///         The selection, the grid, handles and everything else that belongs to working are drawn over it, the same way for every look,
///         unless it is a finished picture: see <see cref="ViewLookAttribute.IsFinished" />.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IViewLook : IModule
{
    void Draw(IViewFrame frame);
}

/// <summary>What a look is called. Every <see cref="IViewLook" /> needs one.</summary>
/// <param name="name">For commands and settings: lowercase and unique.</param>
/// <param name="title">For people, in English. Translations have the key <c>map.look.</c> and then the name.</param>
/// <param name="order">Its place in the list, smallest first.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ViewLookAttribute(string name, string title, int order) : Attribute
{
    public string Name => name;

    public string Title => title;

    public int Order => order;

    /// <summary>The key that chooses it on the wheel, a letter or a digit that no other look has. <c>L</c> goes back to the look before. Without one it gets one that is free.</summary>
    public Key Letter
    {
        get;
        init;
    }

    /// <summary>What it shows, in one English sentence.</summary>
    public string Description
    {
        get;
        init;
    } = "";

    /// <summary>
    ///     Whether it shows the level as somebody would see it who does not work on it. Nothing is drawn over it then: no grid, no selection, no
    ///     handles, no marks of lights and other points, and blocks that mean something to the game have their own materials. The mouse only
    ///     moves the camera there. Whoever draws or reacts in a view asks <see cref="IMapContext.IsFinished" />.
    /// </summary>
    public bool IsFinished
    {
        get;
        init;
    }

    /// <summary>Whether it is the look for working on what has no shape of its own, such as joints. Marks for that stand out in it, and are quiet in all others.</summary>
    public bool HasClearMarks
    {
        get;
        init;
    }
}

/// <summary>A look that can be chosen.</summary>
public sealed record ViewLookEntry(ViewLookAttribute About, IViewLook Look)
{
    public string Name => About.Name;
}

/// <summary>What everybody has to know about the looks there are.</summary>
public static class ViewLooks
{
    /// <summary>The finished picture. It is always there.</summary>
    public const string Materials = "materials";

    /// <summary>The look the 3D view begins with.</summary>
    public const string Spatial = "sketch";

    /// <summary>The look the flat views begin with.</summary>
    public const string Lines = "lines";

    /// <summary>What a view shows when its own look is missing or broken: the materials with lines, to work on. It is no look of its own, so nobody can choose it.</summary>
    public const string Plain = "plain";

    /// <summary>The look of a view in which nobody has chosen one.</summary>
    public static string DefaultOf(LevelView view)
    {
        return view == LevelView.Perspective ? Spatial : Lines;
    }

    /// <summary>All looks among some modules, in the order of the list. When two have the same name, the later module replaces the earlier one.</summary>
    public static IReadOnlyList<ViewLookEntry> Among(IEnumerable<object> modules)
    {
        var looks = new Dictionary<string, ViewLookEntry>(StringComparer.Ordinal);
        foreach (var look in modules.OfType<IViewLook>())
        {
            var about = look.GetType().GetCustomAttribute<ViewLookAttribute>()
                        ?? new ViewLookAttribute(look.GetType().Name.ToLowerInvariant(), look.GetType().Name, int.MaxValue);
            looks[about.Name] = new ViewLookEntry(about, look);
        }

        return [.. looks.Values.OrderBy(entry => entry.About.Order).ThenBy(entry => entry.Name, StringComparer.Ordinal)];
    }
}
