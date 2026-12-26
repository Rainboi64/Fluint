//
// MaterialMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Localization;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>Chooses a material for what is selected, or for the picked faces, in a menu at the mouse. The panel Details does the same with a field.</summary>
public sealed class MaterialMenu(MapController map, ILocalizationManager? texts)
{
    // The view in which it opens when that is drawn the next time.
    // So many more fit on the wheel behind the word itself.
    private const int MostOnWheel = 8;

    private string? _opens;

    // What the chosen one is for. Null for the selection.
    private Action<string>? _for;

    /// <summary>What there is to choose from: the materials with a file, those that something in the level has, and none.</summary>
    internal static List<string> NamesIn(MapController map)
    {
        return map.Scene.Objects.Where(item => item.Class == null).SelectMany(item => item.Materials)
            .Concat(map.Materials?.All.Select(material => material.Name) ?? []).Append("").Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Opens it in the view that was used last.</summary>
    public void Open()
    {
        OpenFor(null);
    }

    private void OpenFor(Action<string>? set)
    {
        (_opens, _for) = (map.State.ActiveView, set);
    }

    /// <summary>
    ///     On the wheel: all of them, and behind that the first few, those of the level before those that only have a file. In the order of their names, so that they stay
    ///     where they are.
    /// </summary>
    /// <param name="place">Where on the ring.</param>
    /// <param name="set">Gives the material to whatever it is for.</param>
    /// <param name="isSet">Whether that has it now.</param>
    /// <param name="problem">Why there can be no material now, or null.</param>
    internal IEnumerable<WheelSlice> Slices(WheelPlace place, Action<string> set, Func<string, bool> isSet, string? problem = null)
    {
        const string id = "material";
        const Key letter = Key.A;
        yield return new WheelSlice(id, texts.Text("wheel.material", "Material"), letter, () => OpenFor(set)) { Place = place, Problem = problem, OtherWords = texts.Text("wheel.material.words", "paint colour color texture") };
        if (problem != null)
        {
            yield break;
        }

        var used = map.Scene.Objects.Where(item => item.Class == null).SelectMany(item => item.Materials).Where(name => name.Length > 0).Distinct().Order(StringComparer.OrdinalIgnoreCase);
        List<string> names = [.. used.Concat(NamesIn(map).Where(name => name.Length > 0)).Distinct().Take(MostOnWheel)];
        var letters = WheelChoices.LettersOf(names, letter);
        foreach (var slice in WheelChoices.Of(id, names.Select((name, index) => (name, name, letters[index], name)), isSet, set))
        {
            yield return slice;
        }
    }

    internal void Show(IPanelUi ui, string view)
    {
        if (CommandContext.Current != null)
        {
            return; // An agent has the field in Details. Here it would read all materials with every view.
        }

        var opens = _opens == view;
        _opens = opens ? null : _opens;
        if (ui.Menu("materials", opens, Items, texts.Text("material.search", "Find a material")) is { } chosen)
        {
            (_for ?? map.Actions.SetMaterial)(chosen);
        }
    }

    private IReadOnlyList<PanelMenuItem> Items()
    {
        return [.. NamesIn(map).Select(name => new PanelMenuItem(name, name.Length > 0 ? name : texts.Text("details.none", "None")))];
    }
}
