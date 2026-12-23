using Fluint.Layer.Commands;

namespace Fluint.Commands.Tests;

public enum Shape
{
    Cube,
    Sphere,
    RoundedCube
}

/// <summary>A command with one parameter of every kind, to bind against.</summary>
[Command("sample", "Has one parameter of every kind.", Access = CommandAccess.Write)]
public class Sample : Command<Sample.Arguments>
{
    public Arguments Last
    {
        get;
        private set;
    }

    public override CommandResult Run(Arguments arguments)
    {
        Last = arguments;
        return CommandResult.Ok(new { arguments.Name, arguments.Count });
    }

    public sealed class Arguments
    {
        [Parameter("A name.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("A whole number.", Minimum = 0, Maximum = 10)]
        public required int Count
        {
            get;
            init;
        }

        [Parameter("A fraction.")]
        public float Scale
        {
            get;
            init;
        } = 1.5f;

        [Parameter("A switch.")]
        public bool Visible
        {
            get;
            init;
        }

        [Parameter("One of a few words.")]
        public Shape Shape
        {
            get;
            init;
        } = Shape.Cube;

        [Parameter("A file.", FilePath = true)]
        public string OutputFile
        {
            get;
            init;
        }

        [Parameter("Any number of whole numbers.")]
        public int[] Ids
        {
            get;
            init;
        } = [];
    }
}

/// <summary>A command that passes the rest of the line on, like 'repeat' does.</summary>
[Command("forward", "Takes a command and the words after it, untouched.")]
public class Forward : Command<Forward.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        return CommandResult.Ok(arguments.Words);
    }

    public sealed class Arguments
    {
        [Parameter("The first word.")]
        public required string Command
        {
            get;
            init;
        }

        [Parameter("Everything after it.", Rest = true)]
        public string[] Words
        {
            get;
            init;
        } = [];
    }
}

/// <summary>A command that takes the rest of the line as one sentence, like 'sql' does.</summary>
[Command("sentence", "Takes one sentence.", Access = CommandAccess.Read)]
public class Sentence : Command<Sentence.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        return CommandResult.Ok(arguments.Text, arguments.Text);
    }

    public sealed class Arguments
    {
        [Parameter("The sentence.", Rest = true)]
        public string Text
        {
            get;
            init;
        }
    }
}

[Command("ping", "Takes nothing.", Access = CommandAccess.Read)]
public class Ping : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        return CommandResult.Ok("pong", "pong");
    }
}

// ---- declarations that are wrong on purpose ----

public class NoAttribute : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments) => CommandResult.Success;
}

[Command("Bad Name", "Spaces and capitals are not allowed.")]
public class BadName : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments) => CommandResult.Success;
}

[Command("rest-first", "The Rest parameter is not the last one.")]
public class RestNotLast : Command<RestNotLast.Arguments>
{
    public override CommandResult Run(Arguments arguments) => CommandResult.Success;

    public sealed class Arguments
    {
        [Parameter("Rest.", Rest = true)]
        public string Text { get; init; }

        [Parameter("After it.")]
        public string More { get; init; }
    }
}

[Command("required-late", "A required parameter after an optional one.")]
public class RequiredAfterOptional : Command<RequiredAfterOptional.Arguments>
{
    public override CommandResult Run(Arguments arguments) => CommandResult.Success;

    public sealed class Arguments
    {
        [Parameter("Optional.")]
        public string First { get; init; }

        [Parameter("Required.")]
        public required string Second { get; init; }
    }
}

[Command("odd-type", "A parameter of a type that has no spelling.")]
public class UnsupportedType : Command<UnsupportedType.Arguments>
{
    public override CommandResult Run(Arguments arguments) => CommandResult.Success;

    public sealed class Arguments
    {
        [Parameter("A date.")]
        public DateTime When { get; init; }
    }
}
