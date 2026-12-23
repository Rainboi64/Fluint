//
// Echo.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Command("echo", "Returns the text it was given.", Access = CommandAccess.Read)]
public class Echo : Command<Echo.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        // Returned, not printed: the console prints a result's message, and any other caller gets the text too.
        return CommandResult.Ok(arguments.Text, arguments.Text);
    }

    public sealed class Arguments
    {
        [Parameter("The text to give back.", Rest = true)]
        public string Text
        {
            get;
            init;
        } = "";
    }
}
