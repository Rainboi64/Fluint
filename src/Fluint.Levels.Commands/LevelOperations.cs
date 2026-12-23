//
// LevelOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-operations", "Lists the operations that level-edit accepts, or explains one with all its parameters.", Access = CommandAccess.Read)]
public sealed class LevelOperations(ILevelEditor? editor = null) : LevelCommand<LevelOperations.Arguments>(null)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var operations = Need(editor).GetOperations();
        if (string.IsNullOrEmpty(arguments.Name))
        {
            // Callers get the text and the data, so the descriptions are only in one of them.
            return Answer(new { Operations = operations.Select(operation => operation.Name) },
                string.Join('\n', operations.Select(operation => $"{operation.Name}: {operation.Description}")));
        }

        var found = operations.FirstOrDefault(operation => operation.Name == arguments.Name)
                    ?? throw new LevelEditException("unknown_operation", $"There is no operation \"{arguments.Name}\".",
                        $"There are {string.Join(", ", operations.Select(operation => operation.Name))}.");
        return Answer(found, string.Join('\n', [$"{found.Name}: {found.Description}",
            .. found.Parameters.Select(parameter => $"  {parameter.Name} ({parameter.Type}{(parameter.Required ? ", required" : parameter.Default != null ? $", default {parameter.Default}" : "")}): {parameter.Description}")]));
    }

    public sealed class Arguments
    {
        [Parameter("The operation to explain, such as \"create_room\".")]
        public string? Name
        {
            get;
            init;
        }
    }
}
