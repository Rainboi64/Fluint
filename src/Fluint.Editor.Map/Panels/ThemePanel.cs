//
// ThemePanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>Every colour and size of the theme, to play with. All of Fluint follows at once, and what is chosen is saved.</summary>
/// <remarks>It has no undo of its own: it uses the one of <see cref="ITheme" />, together with the commands and the theme file.</remarks>
public sealed class ThemePanel(ITheme theme, ILocalizationManager texts) : IEditorPanel
{
    public const string PanelId = "theme";

    private static readonly (string Id, string Title, ThemeColor First)[] Groups =
    [
        ("surfaces", "Surfaces", ThemeColor.Backdrop), ("text", "Text", ThemeColor.Text), ("accent", "Accent", ThemeColor.Accent),
        ("meaning", "Meaning", ThemeColor.Pending), ("axes", "Axes", ThemeColor.AxisX), ("level", "Level", ThemeColor.Wire),
        ("grids", "Grids", ThemeColor.GridMinor), ("messages", "Messages", ThemeColor.Success)
    ];

    private string _problem = "";
    private string _search = "";

    public string Id => PanelId;

    public string Title => Text("title", "Theme");

    public void Draw(IPanelUi ui)
    {
        ui.Text(Text("about", "Changes show at once and are saved. The undo here is not the one of the level."), ThemeColor.Muted);
        DrawPresets(ui);
        using (ui.Columns(2))
        {
            if (ui.Button("undo", Text("undo", "Undo"), hint: Text("undo.hint", "Takes back the newest change of the theme, whoever made it.")))
            {
                Try(by => theme.Undo(by));
            }

            using (ui.Disabled(ThemeRole.All.All(role => !IsChanged(role))))
            {
                if (ui.Button("reset_all", Text("reset_all", "Reset all"), hint: Text("reset_all.hint", "Gives everything its default again. It can be undone.")))
                {
                    Try(by => theme.Reset([], by));
                }
            }
        }

        if (_problem.Length > 0)
        {
            ui.Text(_problem, ThemeColor.Problem);
        }

        ui.TextField("search", ref _search, "", Text("search", "Search"), true);
        string? group = null;
        foreach (var role in ThemeRole.All)
        {
            if (_search.Length > 0 && !NameOf(role).Contains(_search, StringComparison.OrdinalIgnoreCase)
                                   && !HintOf(role).Contains(_search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (GroupOf(role) is var title && title != group)
            {
                ui.Heading(group = title);
            }

            DrawRole(ui, role);
        }
    }

    // Several of them are one choice, and what somebody made from them is none of them.
    private void DrawPresets(IPanelUi ui)
    {
        var titles = theme.Presets.ToDictionary(TitleOf, preset => preset.Id);
        var look = theme.Presets.FirstOrDefault(preset => preset.Is(theme.Current)) is { } used ? TitleOf(used) : "";
        if (ui.Choice("look", ref look, [.. titles.Keys], Text("look", "Look"), placeholder: Text("look.own", "Your own"),
                hint: Text("look.hint", "Gives everything the values of a look that comes with Fluint. It can be undone.")))
        {
            Try(by => theme.Use(titles[look], by));
        }

        string TitleOf(ThemePreset preset)
        {
            return Text($"look.{preset.Id}", preset.Title);
        }
    }

    private void DrawRole(IPanelUi ui, ThemeRole role)
    {
        var (id, name, hint) = (IdOf(role), NameOf(role), HintOf(role));
        if (role.IsColor)
        {
            var color = theme.Current[Enum.Parse<ThemeColor>(role.Name)];
            if (ui.Color(id, ref color, name, hint))
            {
                Set(ui, role, $"#{color:X6}");
            }
        }
        else
        {
            var size = theme.Current[Enum.Parse<ThemeSize>(role.Name)];
            if (!role.IsPair)
            {
                if (ui.Slider(id, ref size.X, role.Minimum, role.Maximum, name, hint))
                {
                    Set(ui, role, Write(size.X));
                }
            }
            else
            {
                // After the second slider ui.IsContinuing is about that one, so each is handled at once.
                if (ui.Slider($"{id}.across", ref size.X, role.Minimum, role.Maximum, Text("across", "{0}, across", name), hint))
                {
                    Set(ui, role, Write(size));
                }

                if (ui.Slider($"{id}.down", ref size.Y, role.Minimum, role.Maximum, Text("down", "{0}, down", name), hint))
                {
                    Set(ui, role, Write(size));
                }
            }
        }

        if (IsChanged(role) && ui.Button($"reset.{id}", Text("reset", "Reset to {0}", role.Default)))
        {
            Try(by => theme.Reset([role.Name], by));
        }
    }

    private void Set(IPanelUi ui, ThemeRole role, string value)
    {
        var isMore = ui.IsContinuing;
        Try(by => theme.Set([KeyValuePair.Create(role.Name, value)], by, isMore));
    }

    // For example when the file cannot be read: the panel stays, and says why nothing changes.
    private void Try(Action<string> change)
    {
        try
        {
            // An agent uses the panel from inside a command, a person from none.
            change(CommandContext.Current?.Caller.Name ?? "You");
            _problem = "";
        }
        catch (ThemeException exception)
        {
            _problem = exception.Message;
        }
    }

    private bool IsChanged(ThemeRole role)
    {
        return theme.Current[role] != role.Default;
    }

    private string GroupOf(ThemeRole role)
    {
        if (!role.IsColor)
        {
            return Text("group.sizes", "Sizes");
        }

        var color = Enum.Parse<ThemeColor>(role.Name);
        var (id, title, _) = Groups.Last(group => group.First <= color);
        return Text($"group.{id}", title);
    }

    private string NameOf(ThemeRole role)
    {
        var words = IdOf(role).Replace('_', ' ');
        return Text(IdOf(role), char.ToUpperInvariant(words[0]) + words[1..]);
    }

    private string HintOf(ThemeRole role)
    {
        return Text($"{IdOf(role)}.hint", role.Description);
    }

    private static string IdOf(ThemeRole role)
    {
        return CommandNaming.ToSnakeCase(role.Name);
    }

    private static string Write(float size)
    {
        return size.ToString(CultureInfo.InvariantCulture);
    }

    private static string Write(Vector2 size)
    {
        return $"{Write(size.X)} {Write(size.Y)}";
    }

    private string Text(string name, string english, string value = "")
    {
        return texts.Fetch($"theme.{name}", english).Replace("{0}", value);
    }
}
