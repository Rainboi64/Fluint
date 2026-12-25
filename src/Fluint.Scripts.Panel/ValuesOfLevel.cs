//
// ValuesOfLevel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Panel;

/// <summary>Who does what with the values that scripts share: in the panel "Details" for the whole level, and for an object with those that its scripts meet others in.</summary>
/// <remarks>Scripts are not joined by hand, so this is where one sees that rain and settlers have something to do with each other.</remarks>
public sealed class ValuesOfLevel(LevelWorkspace workspace, IScriptEditor editor, ILevelScripts? scripts = null, IVirtualFileSystem? project = null, IPanelLayout? layout = null, ILocalizationManager? texts = null)
    : ILevelDetails, IObjectDetails
{
    // While the level plays the numbers change all the time. Nobody can read them faster than this, in milliseconds.
    private const long Pause = 250;

    private (LevelDocument? Of, long Level, long Files, bool Plays, long Time) _shown;
    private IReadOnlyList<SharedValueReport> _values = [];

    public bool Knows(LevelDocument document)
    {
        return ValuesIn(document).Count > 0;
    }

    public void Draw(IPanelUi ui, IMapContext context)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(context);
        ui.Heading(texts.Text("values", "What scripts share"), true);
        foreach (var value in ValuesIn(context.Document))
        {
            Draw(ui, context, value, $"value.{value.Value.Name}");
        }
    }

    public bool Knows(LevelDocument document, Entity entity)
    {
        return Of(document, entity).Any();
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(context);
        var id = context.Document.IdOf(entity);
        foreach (var value in Of(context.Document, entity).ToList())
        {
            Draw(ui, context, value, $"value.{id}.{value.Value.Name}");
        }
    }

    private IEnumerable<SharedValueReport> Of(LevelDocument document, Entity entity)
    {
        var id = document.IdOf(entity);
        var height = document.Registry.TryGet<HeightSurface>(entity, out var surface) ? surface.Value : null;
        return ValuesIn(document).Where(value => value.Value.Name == height || value.Users.Any(user => user.Object == id));
    }

    private void Draw(IPanelUi ui, IMapContext context, SharedValueReport report, string id)
    {
        var value = report.Value;
        ui.Heading(value.Name, note: value.Grid.Length == 0 ? texts.Text("values.one", "{0}, one for the level", value.Type) : texts.Text("values.cells", "{0} in every cell of {1}", value.Type, value.Grid));
        if (value.About.Length > 0)
        {
            ui.Text(value.About, ThemeColor.Muted);
        }

        if (report.Now is { } now)
        {
            ui.Text(texts.Text("values.now", "Now {0}", ShortOf(now)));
        }
        else if (report.Cells > 0)
        {
            ui.Text(texts.Text("values.filled", "Something in {0} cells", report.Cells));
        }

        // A hundred houses with the same script are one line.
        foreach (var (who, i) in report.Users.GroupBy(user => (user.Script, user.Reads, user.Sets, user.Adds)).Select((group, i) => (group, i)))
        {
            var objects = who.Select(user => (user.Object, user.Name)).Distinct().ToList();
            using (ui.Line())
            {
                if (ui.Link($"{id}.{i}", ScriptFiles.NameOf(who.Key.Script), hint: texts.Text("values.open", "Shows how {0} is drawn, in the panel Script.", who.Key.Script)))
                {
                    Open(context, who.Key.Script);
                    return;
                }

                ui.Text(DoesWhat(who.Key.Reads, who.Key.Sets, who.Key.Adds), ThemeColor.Muted);
                if (objects.Count > 1)
                {
                    ui.Text(texts.Text("values.many", "on {0} objects", objects.Count), ThemeColor.Muted);
                }
                else if (!objects[0].Object.IsNone && ui.Link($"{id}.{i}.on", objects[0].Name, ThemeColor.Muted, texts.Text("values.select", "Selects it.")))
                {
                    context.Session.Selection = LevelSelection.Of(objects[0].Object);
                    return;
                }
            }
        }

        foreach (var problem in report.Problems)
        {
            ui.Text($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError ? ThemeColor.Problem : ThemeColor.Warning);
        }
    }

    private string DoesWhat(bool reads, bool sets, bool adds)
    {
        var all = new List<string>();
        if (reads)
        {
            all.Add(texts.Text("values.reads", "reads it"));
        }

        if (sets)
        {
            all.Add(texts.Text("values.sets", "sets it"));
        }

        if (adds)
        {
            all.Add(texts.Text("values.adds", "adds to it"));
        }

        return all.Count == 0 ? texts.Text("values.names", "only names it") : string.Join(", ", all);
    }

    private static string ShortOf(string json)
    {
        return double.TryParse(json, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? Math.Round(number, 3).ToString(CultureInfo.InvariantCulture) : json;
    }

    private void Open(IMapContext context, string path)
    {
        try
        {
            Opening.Open(workspace, editor, layout, path, "", Board.By);
        }
        catch (LevelEditException exception)
        {
            context.Say($"{exception.Message} {exception.Hint}".TrimEnd(), true);
        }
    }

    // Asked for on every picture, and it reads all scripts of the level.
    private IReadOnlyList<SharedValueReport> ValuesIn(LevelDocument document)
    {
        if (scripts == null)
        {
            return [];
        }

        var plays = document.Motion.State != MotionState.Stopped;
        var key = (document, document.ContentRevision, project?.Revision ?? 0, plays, plays ? Environment.TickCount64 / Pause : 0);
        if (_shown != key)
        {
            _shown = key;
            try
            {
                _values = scripts.ValuesOf(document);
            }
            catch (LevelEditException)
            {
                _values = []; // Whoever has the script that does not work says why.
            }
        }

        return _values;
    }
}
