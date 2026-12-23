using Fluint.Layer.Commands;

namespace Fluint.Commands.Tests.ExternalModule;

public enum Mood
{
    Friendly,
    VeryFormal
}

/// <summary>
///     A command as a third party would write it: it knows Fluint.Layer and nothing else.
/// </summary>
[Command("greet", "Greets someone.", Access = CommandAccess.Read)]
public class Greet : Command<Greet.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        var greeting = arguments.Mood == Mood.VeryFormal ? "Good day" : "Hello";
        var lines = Enumerable.Repeat($"{greeting}, {arguments.Name}.", arguments.Times).ToArray();

        return CommandResult.Ok(new { lines, mood = arguments.Mood.ToString() }, string.Join('\n', lines));
    }

    public sealed class Arguments
    {
        [Parameter("Who to greet.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("How many times.", Minimum = 1, Maximum = 5)]
        public int Times
        {
            get;
            init;
        } = 1;

        [Parameter("The tone of the greeting.")]
        public Mood Mood
        {
            get;
            init;
        } = Mood.Friendly;
    }
}
