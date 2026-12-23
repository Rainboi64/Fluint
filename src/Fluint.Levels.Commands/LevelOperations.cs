//
// LevelOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-operations", "Lists the operations that level-edit accepts, or explains some of them with all their parameters and defaults. " +
                             "Ask for all you need in one call; \"all\" explains every one.", Access = CommandAccess.Read)]
public sealed class LevelOperations(ILevelEditor? editor = null) : LevelCommand<LevelOperations.Arguments>(null)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var operations = Need(editor).GetOperations();
        if (arguments.Names.Length == 0)
        {
            // Callers get the text and the data, so the descriptions are only in one of them.
            return Answer(new { Operations = operations.Select(operation => operation.Name) },
                string.Join('\n', operations.Select(operation => $"{operation.Name}: {operation.Description}")));
        }

        var found = arguments.Names.Contains("all")
            ? operations
            : arguments.Names.Distinct().Select(name => operations.FirstOrDefault(operation => operation.Name == name)
                                                        ?? throw new LevelEditException("unknown_operation", $"There is no operation \"{name}\".",
                                                            $"There are {string.Join(", ", operations.Select(operation => operation.Name))}.")).ToList();
        return Answer(new { Operations = found.Select(Data) },
            TextFor($"{found.Count} operations.", () => string.Join("\n\n", found.Select(Explain))));
    }

    // Only what is not the usual case, because there are hundreds of parameters.
    private static object Data(OperationInfo operation)
    {
        return new
        {
            operation.Name,
            operation.Description,
            Parameters = operation.Parameters.Select(parameter => new
            {
                parameter.Name,
                parameter.Type,
                Required = parameter.Required ? true : (bool?)null,
                parameter.Default,
                parameter.Choices,
                parameter.Description
            })
        };
    }

    private static string Explain(OperationInfo found)
    {
        return string.Join('\n', (IEnumerable<string>)[$"{found.Name}: {found.Description}",
            .. found.Parameters.Select(parameter => $"  {parameter.Name} ({parameter.Type}{(parameter.Required ? ", required" : parameter.Default != null ? $", default {parameter.Default}" : "")}): {parameter.Description}")]);
    }

    public sealed class Arguments
    {
        [Parameter("The operations to explain, such as \"create_room\" and \"create_door\", or \"all\". Left out: only list them.")]
        public string[] Names
        {
            get;
            init;
        } = [];
    }
}
