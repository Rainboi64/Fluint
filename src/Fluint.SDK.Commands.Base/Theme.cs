//
// Theme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.UI;

namespace Fluint.SDK.Commands.Base;

/// <summary>What the commands for the theme share: who asks, and how an answer or a refusal looks.</summary>
public abstract class ThemeCommand<TArguments>(ITheme theme) : Command<TArguments> where TArguments : class
{
    protected ITheme Theme => theme;

    protected CommandResult Change(Func<ITheme, string, ThemeChange> change)
    {
        if (theme is null)
        {
            return CommandResult.Error("No loaded module provides a theme.");
        }

        try
        {
            return change(theme, Context.Caller.Name) is { } done
                ? CommandResult.Ok(new
                {
                    values = done.Roles.ToDictionary(CommandNaming.ToSnakeCase, name => theme.Current[ThemeRole.Find(name)])
                }, done.Text)
                : CommandResult.Text("Nothing changed: the theme has these values already.");
        }
        catch (ThemeException exception)
        {
            return CommandResult.Error(exception.Message);
        }
    }
}

[Command("theme", "Shows the look of Fluint: every colour and size there is, what it is for, its value and its default. Change them with theme-set.",
    Access = CommandAccess.Read)]
public sealed class ThemeShow(ITheme theme = null) : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        if (theme is null)
        {
            return CommandResult.Error("No loaded module provides a theme.");
        }

        var current = theme.Current;
        var values = ThemeRole.All.ToDictionary(role => CommandNaming.ToSnakeCase(role.Name), role => current[role]);
        return CommandResult.Ok(new { values },
            string.Join('\n', ThemeRole.All.Select(role =>
                $"{CommandNaming.ToSnakeCase(role.Name),-20} {current[role],-8} {(current[role] == role.Default ? " " : $"(default {role.Default})")} {role.Description}")));
    }
}

[Command("theme-set", "Changes colours and sizes of Fluint's look, all given ones or none. It shows at once, is saved, and the person at the screen is told. " +
                      "theme-undo takes it back; undo in a level does not. See theme for the names.", Access = CommandAccess.Write)]
public sealed class ThemeSet(ITheme theme = null) : ThemeCommand<ThemeSet.Arguments>(theme)
{
    public override CommandResult Run(Arguments arguments)
    {
        var values = new List<KeyValuePair<string, string>>();
        foreach (var entry in arguments.Values)
        {
            var parts = entry.Split('=', 2);
            if (parts.Length < 2)
            {
                return CommandResult.Error($"\"{entry}\" is not name=value, for example accent=#B79CF0.");
            }

            values.Add(new(parts[0], parts[1]));
        }

        return values.Count == 0
            ? CommandResult.Error("Give at least one name=value, for example accent=#B79CF0.")
            : Change((all, by) => all.Set(values, by));
    }

    public sealed class Arguments
    {
        [Parameter("One or more name=value: a colour as #RRGGBB, a size as one number or as two for across and down. " +
                   "For example accent=#B79CF0 frame_rounding=0 window_padding=12,12.")]
        public required string[] Values
        {
            get;
            init;
        }
    }
}

[Command("theme-reset", "Gives colours and sizes of Fluint's look their defaults again. theme-undo takes it back.", Access = CommandAccess.Write)]
public sealed class ThemeReset(ITheme theme = null) : ThemeCommand<ThemeReset.Arguments>(theme)
{
    public override CommandResult Run(Arguments arguments)
    {
        return Change((all, by) => all.Reset(arguments.Names, by));
    }

    public sealed class Arguments
    {
        [Parameter("Which ones, for example accent. All of them when left out.")]
        public string[] Names
        {
            get;
            init;
        } = [];
    }
}

[Command("theme-use", "Gives all of Fluint one of the looks that come with it, such as the one it had before. theme-undo takes it back. Without a name it says which there are.",
    Access = CommandAccess.Write)]
public sealed class ThemeUse(ITheme theme = null) : ThemeCommand<ThemeUse.Arguments>(theme)
{
    public override CommandResult Run(Arguments arguments)
    {
        return arguments.Name.Length > 0 || Theme is null
            ? Change((all, by) => all.Use(arguments.Name, by))
            : CommandResult.Ok(new { looks = Theme.Presets.Select(preset => new { preset.Id, preset.Description, used = preset.Is(Theme.Current) }) },
                string.Join('\n', Theme.Presets.Select(preset => $"{preset.Id,-20} {preset.Description}{(preset.Is(Theme.Current) ? " It is the one in use." : "")}")));
    }

    public sealed class Arguments
    {
        [Parameter("Which one, for example purple.")]
        public string Name
        {
            get;
            init;
        } = "";
    }
}

[Command("theme-undo", "Takes back the newest change of the theme, whoever made it. Repeat it for the ones before. Levels have an undo of their own.",
    Access = CommandAccess.Write)]
public sealed class ThemeUndo(ITheme theme = null) : ThemeCommand<NoArguments>(theme)
{
    public override CommandResult Run(NoArguments arguments)
    {
        return Change((all, by) => all.Undo(by));
    }
}
