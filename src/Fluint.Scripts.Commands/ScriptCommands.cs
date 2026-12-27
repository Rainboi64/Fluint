//
// ScriptCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Commands;

[Command("script-boxes", "Lists the boxes that the script of a material can be built of, with their inputs and outputs. \"get:Name\", \"set:Name\" and \"increase:Name\" for variables and \"call:Name\" for functions " +
                         "of the script itself are not in the list. A script is a text file that file-write makes. See script-check.", Access = CommandAccess.Read)]
public sealed class ScriptBoxes(IProjectScripts? scripts = null) : ScriptCommand<ScriptBoxes.Arguments>
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var boxes = (scripts ?? throw Missing(nameof(IProjectScripts))).GetBoxes().Where(box => box.Name.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = new StringBuilder($"{boxes.Count} boxes.");
        foreach (var box in boxes)
        {
            text.Append($"\n{box.Name}{(box.OnlyCalculates ? "" : " (acts)")}: {box.About}");
            Add("in", box.Inputs.Select(input => $"{input.Name} ({input.Type}{(input.Default == null ? "" : $", {input.Default}")})"));
            Add("out", box.Outputs.Select(output => $"{output.Name} ({output.Type})"));
            Add("then", box.Then.Where(then => then.Length > 0));
        }

        return Answer(new { Boxes = boxes }, text.ToString());

        void Add(string title, IEnumerable<string> items)
        {
            if (string.Join(", ", items) is { Length: > 0 } list)
            {
                text.Append($"\n  {title}: {list}");
            }
        }
    }

    public sealed class Arguments
    {
        [Parameter("Only those with this in their name.")]
        public string Name { get; init; } = "";
    }
}

[Command("script-check", "Says everything that is wrong with a script of the project, also what a graphics card cannot do. A script has one JSON object in each line: " +
                         """{"fluint_script":1,"about":"Rusty steel."} then variables {"variable":"Rust","type":"number","default":0.4,"setting":true,"min":0,"max":1} and boxes """ +
                         """{"name":"point","box":"point"} {"name":"spots","box":"noise","from":{"at":"point.at"},"set":{"size":0.3}} {"name":"surface","box":"surface","from":{"bumps":"spots"}}. """ +
                         """In a box, "then" is the white wire to what comes next, "from" the wires into inputs, and "set" typed values.""", Access = CommandAccess.Read)]
public sealed class ScriptCheck(IProjectScripts? scripts = null) : ScriptCommand<ScriptCheck.Arguments>
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = ScriptFiles.PathFor(arguments.Script);
        var problems = (scripts ?? throw Missing(nameof(IProjectScripts))).Check(path);
        var works = !problems.Any(problem => problem.IsError);
        return Answer(new { Script = path, Works = works, Problems = problems },
            string.Join('\n', [$"{path} {(works ? "works." : "does not work.")}", .. problems.Select(problem => $"  {TextOf(problem)}")]));
    }

    public sealed class Arguments
    {
        [Parameter("The script: \"wood\" is materials/wood.script.")]
        public required string Script { get; init; }
    }
}
