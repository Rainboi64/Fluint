//
// ModuleCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;

namespace Fluint.Modularity.Base.Commands;

// Thin commands on top of IModuleWorkshop. Those that only handle source are Read or Write, so an agent may use them:
// nothing it writes runs by that. Building does not run it either; the compiler is a library that only reads text.
// Whatever runs a module's code, or changes which version runs, is Dangerous and hidden from agents. In its place an
// agent has module-ask, with which the person at the window decides.
//
// They run on the caller's thread because building and testing take seconds. The swap itself moves to the main
// thread on its own.

public sealed class ModuleArguments
{
    [Parameter("The module's assembly name, such as My.Module.")]
    public required string Module
    {
        get;
        init;
    }
}

public sealed class VersionArguments
{
    [Parameter("The module's assembly name, such as My.Module.")]
    public required string Module
    {
        get;
        init;
    }

    [Parameter("A version number, as printed by module-build.", Minimum = 0)]
    public required int Version
    {
        get;
        init;
    }
}

[Command("module-list", "Lists every module with its version, its swap level and the reason for that level.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ModuleList(IModuleSwapper swapper) : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        var modules = swapper.Modules;
        var table = new ConsoleTable("Module", "Version", "Swap level", "Reason");

        foreach (var module in modules)
        {
            table.AddRow(module.Name, module.Version == 0 ? "shipped" : module.Version, module.Level, module.Reason);
        }

        return CommandResult.Ok(modules.Select(module => new
        {
            module.Name, module.Version, Level = module.Level.ToString(), module.Reason
        }).ToArray(), table.ToMarkDownString());
    }
}

[Command("module-create", "Creates the source of a new module from the template.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class ModuleCreate(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var folder = workshop.Create(arguments.Module);
        var files = workshop.ListFiles(arguments.Module);
        return CommandResult.Ok(new { folder, files }, $"{folder}\n  {string.Join("\n  ", files)}");
    }
}

[Command("module-files", "Lists the source files of a module.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ModuleFiles(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var files = workshop.ListFiles(arguments.Module);
        return CommandResult.Ok(files, string.Join("\n", files));
    }
}

[Command("module-read", "Reads a source file of a module.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ModuleRead(IModuleWorkshop workshop) : Command<ModuleRead.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        return CommandResult.Ok(workshop.ReadFile(arguments.Module, arguments.Path));
    }

    public sealed class Arguments
    {
        [Parameter("The module's assembly name.")]
        public required string Module
        {
            get;
            init;
        }

        [Parameter("The file, relative to the module's folder.")]
        public required string Path
        {
            get;
            init;
        }
    }
}

[Command("module-write", "Creates or replaces a source file of a module.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class ModuleWrite(IModuleWorkshop workshop) : Command<ModuleWrite.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        workshop.WriteFile(arguments.Module, arguments.Path, arguments.Content);
        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("The module's assembly name.")]
        public required string Module
        {
            get;
            init;
        }

        [Parameter("The file, relative to the module's folder.")]
        public required string Path
        {
            get;
            init;
        }

        [Parameter("The complete new content of the file.", Rest = true)]
        public required string Content
        {
            get;
            init;
        }
    }
}

[Command("module-build", "Compiles a module and stores the result as a new version.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class ModuleBuild(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var report = workshop.Build(arguments.Module);
        return Report.From(report.Succeeded, report);
    }
}

[Command("module-test", "Loads a version in a separate process and runs its tests there.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleTest(IModuleWorkshop workshop) : Command<VersionArguments>
{
    public override CommandResult Run(VersionArguments arguments)
    {
        var report = workshop.Test(arguments.Module, arguments.Version);
        return Report.From(report.Passed, report);
    }
}

[Command("module-swap", "Replaces a running module by a tested version. Version 0 is the one that came with Fluint.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleSwap(IModuleWorkshop workshop) : Command<VersionArguments>
{
    public override CommandResult Run(VersionArguments arguments)
    {
        var report = workshop.Swap(arguments.Module, arguments.Version);
        return Report.From(report.Succeeded, report);
    }
}

[Command("module-update", "Builds, tests and swaps in a module. Stops at the first step that fails.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleUpdate(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var report = workshop.Update(arguments.Module);
        return Report.From(report.Succeeded, report);
    }
}

[Command("module-ask", "Asks the person at the window whether a built version may be tested and swapped in. Returns at once with the number of " +
                       "the request; tell the person to look at the map editor, and call module-answer to see what they decided. " +
                       "The answer counts once, for this version. Changing the source makes it a new question.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class ModuleAsk(IModuleWorkshop workshop) : Command<ModuleAsk.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        var request = workshop.AskToUpdate(arguments.Module, arguments.Version, arguments.Purpose);
        return request.State == ApprovalState.Refused ? CommandResult.Error(request.Text) : Report.From(request);
    }

    public sealed class Arguments
    {
        [Parameter("The module's assembly name.")]
        public required string Module
        {
            get;
            init;
        }

        [Parameter("The version number that module-build printed.", Minimum = 1)]
        public required int Version
        {
            get;
            init;
        }

        [Parameter("One sentence for the person: what the module does.", Rest = true)]
        public required string Purpose
        {
            get;
            init;
        }
    }
}

[Command("module-answer", "What became of a request made with module-ask: waiting, refused and why, or how the test and the swap went.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ModuleAnswer(IApprovalRequests? approvals = null) : Command<ModuleAnswer.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        return approvals?.Find(arguments.Request) is { Question.Kind: "module" } request
            ? Report.From(request)
            : CommandResult.Error($"There is no request {arguments.Request}. Requests are forgotten when Fluint ends.");
    }

    public sealed class Arguments
    {
        [Parameter("The number that module-ask returned.", Minimum = 1)]
        public required int Request
        {
            get;
            init;
        }
    }
}

[Command("module-rollback", "Goes back to the tested version before the current one.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleRollBack(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var report = workshop.RollBack(arguments.Module);
        return Report.From(report.Succeeded, report);
    }
}

[Command("module-versions", "Lists the stored versions of a module.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ModuleVersions(IModuleWorkshop workshop) : Command<ModuleArguments>
{
    public override CommandResult Run(ModuleArguments arguments)
    {
        var versions = workshop.GetVersions(arguments.Module);
        return CommandResult.Ok(versions, string.Join("\n", versions.Select(version =>
            $"{version.Version}  {version.BuiltAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}  " +
            version.Tested switch { true => "passed", false => "failed", null => "not tested" })));
    }
}

[Command("module-log", "Shows what was done with modules, newest first, and who asked for it.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleLog(IModuleWorkshop workshop) : Command<ModuleLog.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        var entries = workshop.GetLog(Math.Clamp(arguments.Count, 1, 1000));
        return CommandResult.Ok(entries, string.Join("\n", entries.Select(entry =>
            $"{entry.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {entry.Caller ?? "Fluint"}: {entry.Action} {entry.Module}" +
            (entry.Version is { } version ? $" {version}" : "") + (entry.Succeeded ? "" : " (failed)") +
            (entry.Detail is null ? "" : $"  {entry.Detail}"))));
    }

    public sealed class Arguments
    {
        [Parameter("How many lines.")]
        public int Count
        {
            get;
            init;
        } = 20;
    }
}

[Command("module-watch", "Updates a module every time one of its source files is saved. Run it again to stop.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ModuleWatch(IModuleWorkshop workshop) : Command<ModuleArguments>, IDisposable
{
    private readonly Dictionary<string, IDisposable> _watching = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        lock (_watching)
        {
            foreach (var watcher in _watching.Values)
            {
                watcher.Dispose();
            }

            _watching.Clear();
        }
    }

    public override CommandResult Run(ModuleArguments arguments)
    {
        lock (_watching)
        {
            if (_watching.Remove(arguments.Module, out var running))
            {
                running.Dispose();
                return CommandResult.Text($"{arguments.Module} is no longer watched.");
            }

            _watching.Add(arguments.Module, workshop.Watch(arguments.Module,
                report => ConsoleHelper.WriteInfo(report.ToString())));
            return CommandResult.Text($"{arguments.Module} is updated whenever it is saved.");
        }
    }
}

internal static class Report
{
    public static CommandResult From(ApprovalRequest request)
    {
        var state = request.State.ToString().ToLowerInvariant();
        var text = request.State switch
        {
            ApprovalState.Waiting => "The person has not answered yet. The question is in the line at the top of the map editor.",
            ApprovalState.Running => "The person allowed it. It is being tested and swapped in.",
            ApprovalState.Undone => $"It was swapped in, and then the person took it back.\n{request.Text}",
            _ => request.Text
        };

        // Being told no is an answer and not an error of the command.
        return CommandResult.Ok(new { request = request.Id, state, module = request.Question.Subject, text },
            $"Request {request.Id}, {request.Question.Subject}: {state}. {text}");
    }

    public static CommandResult From(bool succeeded, object report)
    {
        return new CommandResult(succeeded ? CommandStatus.Success : CommandStatus.Failure, report, report.ToString());
    }
}
