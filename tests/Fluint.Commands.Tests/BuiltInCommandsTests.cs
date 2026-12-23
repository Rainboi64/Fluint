using Fluint.Layer.Commands;
using Fluint.SDK.Base;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     Checks the declarations of the commands that ship with Fluint, without running any of them: each one
///     has a valid descriptor, and the access levels that matter for safety are pinned here so that changing
///     one is a decision somebody makes on purpose.
/// </summary>
public class BuiltInCommandsTests
{
    private static readonly Dictionary<string, CommandDescriptor> BuiltIn = Describe();

    private static Dictionary<string, CommandDescriptor> Describe()
    {
        var types = new[] { typeof(Exit).Assembly, typeof(HelpCommand).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(ICommand).IsAssignableFrom(type));

        var descriptors = new Dictionary<string, CommandDescriptor>();

        foreach (var type in types)
        {
            // Every built-in command derives from Command<TArguments>; its type argument is the arguments class.
            var arguments = type.BaseType!.GetGenericArguments().Single();
            var descriptor = CommandDescriptor.FromAttributes(type, arguments);

            Assert.True(descriptors.TryAdd(descriptor.Name, descriptor), $"Two commands are called '{descriptor.Name}'.");
        }

        return descriptors;
    }

    [Fact]
    public void EveryBuiltInCommand_HasADescription()
    {
        Assert.True(BuiltIn.Count >= 35, $"Only {BuiltIn.Count} commands were found.");
        Assert.All(BuiltIn.Values, command => Assert.False(string.IsNullOrWhiteSpace(command.Description), command.Name));
        Assert.All(BuiltIn.Values.SelectMany(command => command.Parameters),
            parameter => Assert.False(string.IsNullOrWhiteSpace(parameter.Description), parameter.Name));
    }

    [Theory]
    // End the process, touch files or the network, block, run other commands, or reach into any module.
    [InlineData("exit")]
    [InlineData("write")]
    [InlineData("load")]
    [InlineData("rebuild")]
    [InlineData("read")]
    [InlineData("import-geometry")]
    [InlineData("listen")]
    [InlineData("connect")]
    [InlineData("disconnect")]
    [InlineData("say")]
    [InlineData("async")]
    [InlineData("repeat")]
    [InlineData("sleep")]
    [InlineData("create")]
    [InlineData("singleton")]
    [InlineData("jsonize")]
    [InlineData("adopt")]
    public void CommandsThatReachBeyondTheEditor_AreDangerous(string name)
    {
        Assert.Equal(CommandAccess.Dangerous, BuiltIn[name].Access);
    }

    [Theory]
    [InlineData("help")]
    [InlineData("list")]
    [InlineData("echo")]
    [InlineData("manifest")]
    [InlineData("dump")]
    [InlineData("clients")]
    [InlineData("sql")]
    [InlineData("theme")]
    public void CommandsThatOnlyLook_AreRead(string name)
    {
        Assert.Equal(CommandAccess.Read, BuiltIn[name].Access);
    }

    [Theory]
    [InlineData("mesh-color")]
    [InlineData("shading-mode")]
    [InlineData("selection-mode")]
    [InlineData("render-surfaces")]
    [InlineData("render-wireframe")]
    [InlineData("clear")]
    [InlineData("information")]
    [InlineData("theme-set")]
    [InlineData("theme-reset")]
    [InlineData("theme-undo")]
    public void CommandsThatChangeTheEditor_AreWrite(string name)
    {
        Assert.Equal(CommandAccess.Write, BuiltIn[name].Access);
    }

    [Fact]
    public void Sql_IsRead_ButRestricted()
    {
        // It cannot change anything, yet it shows raw tables (the console history among them), so an agent
        // does not get it unless the allowlist names it.
        Assert.True(BuiltIn["sql"].Restricted);
        Assert.Equal(["sql"], BuiltIn.Values.Where(command => command.Restricted).Select(command => command.Name));
    }

    [Fact]
    public void CommandsThatWaitOrRunOtherCommands_RunOnTheCallersThread()
    {
        // On the main thread these would freeze the window, or wait for commands that are waiting for them.
        foreach (var name in new[] { "sleep", "load", "repeat", "async", "write", "listen", "connect", "import-geometry" })
        {
            Assert.Equal(CommandThread.Caller, BuiltIn[name].Thread);
        }

        Assert.Equal(CommandThread.Main, BuiltIn["mesh-color"].Thread);
    }
}
