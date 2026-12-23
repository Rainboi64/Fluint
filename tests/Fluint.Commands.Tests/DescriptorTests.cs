using System.Reflection;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.SDK.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     A command's description is read from its declaration: the attributes, the property types, the
///     <c>required</c> keyword and the property initialisers.
/// </summary>
public class DescriptorTests
{
    [Fact]
    public void Descriptor_IsReadFromTheDeclaration()
    {
        var descriptor = new Sample().Descriptor;

        Assert.Equal("sample", descriptor.Name);
        Assert.Equal("Has one parameter of every kind.", descriptor.Description);
        Assert.Equal(CommandAccess.Write, descriptor.Access);
        Assert.Equal(CommandThread.Main, descriptor.Thread);

        // Declaration order, with property names turned into snake_case.
        Assert.Equal(["name", "count", "scale", "visible", "shape", "output_file", "ids"],
            descriptor.Parameters.Select(parameter => parameter.Name));

        Assert.Equal(
        [
            CommandParameterKind.String, CommandParameterKind.Integer, CommandParameterKind.Number,
            CommandParameterKind.Boolean, CommandParameterKind.Enum, CommandParameterKind.FilePath,
            CommandParameterKind.Integer
        ], descriptor.Parameters.Select(parameter => parameter.Kind));

        // 'required' in C# is what makes a parameter required.
        Assert.Equal([true, true, false, false, false, false, false],
            descriptor.Parameters.Select(parameter => parameter.Required));

        Assert.Equal(1.5f, descriptor.FindParameter("scale").Default);
        Assert.Equal(Shape.Cube, descriptor.FindParameter("shape").Default);
        Assert.Equal(["cube", "sphere", "rounded_cube"], descriptor.FindParameter("shape").EnumValues);
        Assert.Equal(0, descriptor.FindParameter("count").Minimum);
        Assert.Equal(10, descriptor.FindParameter("count").Maximum);
        Assert.True(descriptor.FindParameter("ids").IsArray);
        Assert.Same(descriptor.FindParameter("output_file"), descriptor.FindParameter("Output-File"));
    }

    [Fact]
    public void Usage_ShowsRequiredOptionalAndRepeatedParameters()
    {
        Assert.Equal("sample <name> <count> [scale] [visible] [shape] [output_file] [ids...]", new Sample().Descriptor.Usage);
        Assert.Equal("forward <command> [words...]", new Forward().Descriptor.Usage);
        Assert.Equal("ping", new Ping().Descriptor.Usage);
    }

    [Fact]
    public void AccessLeftOut_IsDangerous()
    {
        // 'forward' declares no access level. The most restrictive one is the default.
        Assert.Equal(CommandAccess.Dangerous, new Forward().Descriptor.Access);
        Assert.Equal(CommandAccess.Dangerous, new CommandDescriptor { Name = "by-hand" }.Access);
        Assert.Equal(CommandAccess.Dangerous, new CommandAttribute("x", "y").Access);
    }

    [Theory]
    [InlineData(typeof(NoAttribute), "has no [Command(")]
    [InlineData(typeof(BadName), "is named 'Bad Name'")]
    [InlineData(typeof(RestNotLast), "'text' is marked Rest, so it must be the last parameter")]
    [InlineData(typeof(RequiredAfterOptional), "required parameter 'second' comes after optional parameter 'first'")]
    [InlineData(typeof(UnsupportedType), "When is a DateTime, which is not a parameter type")]
    public void WrongDeclarations_AreExplained(Type commandType, string expected)
    {
        var command = (ICommand)Activator.CreateInstance(commandType)!;

        var error = Assert.Throws<CommandDeclarationException>(() => command.Descriptor);

        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("FilePath", "file_path")]
    [InlineData("R", "r")]
    [InlineData("FOV", "fov")]
    [InlineData("HTTPPort", "http_port")]
    [InlineData("X1", "x1")]
    [InlineData("already_snake", "already_snake")]
    public void PropertyNames_BecomeSnakeCase(string property, string expected)
    {
        Assert.Equal(expected, CommandNaming.ToSnakeCase(property));
    }

    // ---- a command from a DLL the tests do not reference ----

    private static Type ExternalCommand()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fluint.Commands.Tests.ExternalModule.dll");
        Assert.True(File.Exists(path), $"The external module was not copied next to the tests: {path}");

        // The way ModulesManager loads a real module.
        return Assembly.LoadFrom(path).GetType("Fluint.Commands.Tests.ExternalModule.Greet", true)!;
    }

    [Fact]
    public void CommandFromAnotherAssembly_IsDescribedBoundAndRun()
    {
        var modules = new ModuleCollection();
        modules.MapTransient(typeof(ICommandRunner), typeof(CommandRunner));
        modules.MapSingleton(typeof(ICommandRegistry), typeof(CommandRegistry));
        Assert.True(modules.AddModule(ExternalCommand()));

        var packet = modules.GenerateModulePacket(null);
        var runner = packet.CreateTransient<ICommandRunner>();

        var descriptor = packet.GetSingleton<ICommandRegistry>().Find("greet").Descriptor;
        Assert.Equal(CommandAccess.Read, descriptor.Access);
        Assert.Equal("greet <name> [times] [mood]", descriptor.Usage);
        Assert.Equal(["friendly", "very_formal"], descriptor.FindParameter("mood").EnumValues);

        using var document = JsonDocument.Parse("""{"name":"Ada","times":2,"mood":"very_formal"}""");
        var fromJson = runner.Run("greet", document.RootElement);
        var fromWords = runner.Run("greet", ["Ada", "2", "very-formal"]);

        Assert.Equal(CommandStatus.Success, fromJson.Status);
        Assert.Equal("Good day, Ada.\nGood day, Ada.", fromJson.Message);
        Assert.Equal(fromJson.Message, fromWords.Message);

        var refused = runner.Run("greet", ["Ada", "9"]);
        Assert.Equal(CommandStatus.Failure, refused.Status);
        Assert.StartsWith("parameter 'times': 9 is above the maximum of 5", refused.Message);
    }
}
