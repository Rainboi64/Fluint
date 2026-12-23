//
// Write.cs
//
// Copyright (C) 2022 Yaman Alhalabi
//

using System.IO;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

// The inner command is marshalled on its own; the file is written off the main thread.
[Command("write", "Runs another command and writes its output to a file.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Write : Command<Write.Arguments>
{
    private readonly ModulePacket _packet;

    public Write(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var runner = _packet.CreateScoped<ICommandRunner>();

        var output = runner.Run(arguments.Command, arguments.CommandArguments);

        // What the console would have shown: the message, or else the data as JSON.
        var text = output.Message
                   ?? (output.Data is null ? "" : JsonSerializer.Serialize(output.Data));

        File.WriteAllText(arguments.Path, text);

        return output;
    }

    public sealed class Arguments
    {
        [Parameter("The file to write. An existing file is replaced.", FilePath = true)]
        public required string Path
        {
            get;
            init;
        }

        [Parameter("The command to run.")]
        public required string Command
        {
            get;
            init;
        }

        [Parameter("The arguments of that command, as they would be typed.", Name = "arguments", Rest = true)]
        public string[] CommandArguments
        {
            get;
            init;
        } = [];
    }
}
