//
// ProjectCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Projects;

/// <summary>What the commands for projects share.</summary>
public abstract class ProjectCommand<TArguments>(IProjectShelf? shelf) : Command<TArguments> where TArguments : class
{
    protected IProjectShelf Shelf => shelf ?? throw new LevelEditException("no_projects", "On this computer a project is a folder.", "Start Fluint with another one to work on that.");

    public override CommandResult Run(TArguments arguments)
    {
        try
        {
            return CommandResult.Text(Do(arguments));
        }
        catch (LevelEditException exception)
        {
            return new CommandResult(CommandStatus.Failure, null, $"{exception.Message} {exception.Hint}".TrimEnd());
        }
    }

    protected abstract string Do(TArguments arguments);

    protected ShelvedProject Named(string name)
    {
        return Shelf.All.FirstOrDefault(project => string.Equals(project.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw new LevelEditException("unknown_project", $"There is no project called \"{name}\".", Shelf.All.Count == 0 ? "There are none yet." : $"There are: {string.Join(", ", Shelf.All.Select(project => project.Name))}.");
    }
}

/// <summary>For commands about one project.</summary>
public sealed class ProjectName
{
    [Parameter("The name of the project. The command projects lists them.")]
    public required string Name { get; init; }
}

[Command("projects", "Lists the projects of the person: name, when changed last, size, and which is open.", Access = CommandAccess.Read)]
public sealed class ProjectsList(IProjectShelf? shelf = null) : ProjectCommand<ProjectsList.Arguments>(shelf)
{
    protected override string Do(Arguments arguments)
    {
        return Shelf.All.Count == 0 ? "There are none yet. What is open becomes one with the first change." : string.Join('\n', Shelf.All.Select(project =>
            FormattableString.Invariant($"{project.Name}  {project.Changed:yyyy-MM-dd HH:mm}  {project.Size / 1024} KB{(project.Id == Shelf.Current ? "  open" : project.IsElsewhere ? "  open in another window" : "")}{(project.IsFolder ? "  a folder" : "")}")));
    }

    public sealed class Arguments;
}

[Command("project-new", "Begins an empty project and opens it. The one before is kept.", Access = CommandAccess.Write)]
public sealed class ProjectNew(IProjectShelf? shelf = null) : ProjectCommand<ProjectNew.Arguments>(shelf)
{
    protected override string Do(Arguments arguments)
    {
        Shelf.New(string.IsNullOrWhiteSpace(arguments.Name) ? null : arguments.Name);
        return "It opens in a moment.";
    }

    public sealed class Arguments
    {
        [Parameter("What it is called. Left out, it gets a name that is free.")]
        public string? Name { get; init; }
    }
}

[Command("project-open", "Opens another project. The one before is kept.", Access = CommandAccess.Write)]
public sealed class ProjectOpen(IProjectShelf? shelf = null) : ProjectCommand<ProjectName>(shelf)
{
    protected override string Do(ProjectName arguments)
    {
        Shelf.Open(Named(arguments.Name).Id);
        return $"{arguments.Name} opens in a moment.";
    }
}

[Command("project-rename", "Gives a project another name.", Access = CommandAccess.Write)]
public sealed class ProjectRename(IProjectShelf? shelf = null) : ProjectCommand<ProjectRename.Arguments>(shelf)
{
    protected override string Do(Arguments arguments)
    {
        Shelf.Rename(Named(arguments.Name).Id, arguments.To);
        return $"{arguments.Name} is called {arguments.To.Trim()} now.";
    }

    public sealed class Arguments
    {
        [Parameter("The name of the project now.")]
        public required string Name { get; init; }

        [Parameter("The new name.")]
        public required string To { get; init; }
    }
}

[Command("project-copy", "Makes a second project with the same content. It is not opened.", Access = CommandAccess.Write)]
public sealed class ProjectCopy(IProjectShelf? shelf = null) : ProjectCommand<ProjectName>(shelf)
{
    protected override string Do(ProjectName arguments)
    {
        Shelf.Copy(Named(arguments.Name).Id);
        return $"There is a copy of {arguments.Name} in a moment.";
    }
}

[Command("project-delete", "Deletes a project. There is no way back.", Access = CommandAccess.Dangerous)]
public sealed class ProjectDelete(IProjectShelf? shelf = null) : ProjectCommand<ProjectName>(shelf)
{
    protected override string Do(ProjectName arguments)
    {
        Shelf.Delete(Named(arguments.Name).Id);
        return $"{arguments.Name} is deleted.";
    }
}

[Command("project-download", "Gives the person the project that is open as a .zip file.", Access = CommandAccess.Dangerous)]
public sealed class ProjectDownload(IProjectShelf? shelf = null) : ProjectCommand<ProjectDownload.Arguments>(shelf)
{
    protected override string Do(Arguments arguments)
    {
        Shelf.Give();
        return "It is in your downloads in a moment.";
    }

    public sealed class Arguments;
}
