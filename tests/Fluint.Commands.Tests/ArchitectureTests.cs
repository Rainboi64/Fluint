using System.Reflection;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.Commands;
using ILogger = Fluint.Layer.Diagnostics.ILogger;
using Fluint.Mcp.Base;
using Fluint.SDK.Base;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     Fluint's rule for modules: contracts live in Fluint.Layer, implementations in modules, and a module
///     references Fluint.Layer only, never another module. These tests fail when one of the command and MCP
///     modules breaks that rule, which a compiler does not notice.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] ModuleProjects =
    [
        "src/Fluint.Mcp.Base/Fluint.Mcp.Base.csproj",
        "src/Fluint.SDK.Base/Fluint.SDK.Base.csproj",
        "src/Fluint.SDK.Commands.Base/Fluint.SDK.Commands.Base.csproj",
        "tests/Fluint.Commands.Tests.ExternalModule/Fluint.Commands.Tests.ExternalModule.csproj"
    ];

    /// <summary>The repository's folder: the first one above the test's folder that holds Fluint.sln.</summary>
    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Fluint.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Fluint.sln was not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void ModuleProjects_ReferenceFluintLayer_AndNoOtherProject()
    {
        foreach (var project in ModuleProjects)
        {
            var references = XDocument.Load(Path.Combine(RepositoryRoot(), project))
                .Descendants("ProjectReference")
                .Select(reference => Path.GetFileName(reference.Attribute("Include")!.Value.Replace('\\', '/')))
                .ToArray();

            Assert.True(references is ["Fluint.Layer.csproj"],
                $"{project} must reference Fluint.Layer only, but references: {string.Join(", ", references)}");
        }
    }

    [Theory]
    [InlineData(typeof(McpCommandServer))]
    [InlineData(typeof(CommandGateway))]
    [InlineData(typeof(Exit))]
    public void ModuleAssemblies_UseNoOtherFluintAssembly(Type typeInModule)
    {
        // The same rule, read from the compiled DLL: what it actually uses, whatever the project file says.
        var fluint = typeInModule.Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name)
            .Where(name => name!.StartsWith("Fluint.", StringComparison.Ordinal));

        Assert.Equal(["Fluint.Layer"], fluint);
    }

    [Fact]
    public void TheMcpModule_ReachesCommandsThroughTheGatewayOnly()
    {
        // No type of the module takes a runner, a registry or a command in a constructor or keeps one in a
        // field. The gateway is the one door, so the policy and the audit log cannot be walked around.
        Type[] forbidden = [typeof(ICommandRunner), typeof(ICommandRegistry), typeof(ICommand)];

        var used = typeof(McpCommandServer).Assembly.GetTypes()
            .SelectMany(type => type
                .GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(field => field.FieldType)
                .Concat(type.GetConstructors().SelectMany(constructor => constructor.GetParameters())
                    .Select(parameter => parameter.ParameterType)))
            .Where(type => forbidden.Any(contract => contract.IsAssignableFrom(type)))
            .Distinct();

        Assert.Empty(used);
    }

    [Theory]
    [InlineData(typeof(ICommandGateway), InitializationMethod.Singleton)]
    [InlineData(typeof(ICommandAccessPolicy), InitializationMethod.Singleton)]
    [InlineData(typeof(ICommandAuditLog), InitializationMethod.Singleton)]
    [InlineData(typeof(ICommandRegistry), InitializationMethod.Singleton)]
    [InlineData(typeof(ICommandRunner), InitializationMethod.Transient)]
    [InlineData(typeof(ICommandServer), InitializationMethod.Instanced)]
    [InlineData(typeof(ICommand), InitializationMethod.Instanced)]
    public void Contracts_LiveInFluintLayer_AndStateTheirLifetime(Type contract, InitializationMethod lifetime)
    {
        Assert.Equal("Fluint.Layer", contract.Assembly.GetName().Name);
        Assert.Equal(lifetime, contract.GetCustomAttribute<Fluint.Layer.InitializationAttribute>()!.InitializationMethod);
    }

    [Fact]
    public void TheContainer_BuildsTheWholeChain_FromConstructorParametersAlone()
    {
        // Registered the way the module scan would do it; nothing is handed in by the test.
        var modules = new Fluint.Layer.DependencyInjection.ModuleCollection();
        Assert.True(modules.AddModule(typeof(CommandRegistry)));
        Assert.True(modules.AddModule(typeof(CommandRunner)));
        Assert.True(modules.AddModule(typeof(CommandGateway)));
        Assert.True(modules.AddModule(typeof(CommandAccessPolicy)));
        Assert.True(modules.AddModule(typeof(HelpCommand)));
        Assert.True(modules.AddModule(typeof(ListCommand)));
        Assert.True(modules.AddModule(typeof(Echo)));
        Assert.True(modules.AddModule(typeof(McpCommandServer)));
        modules.AddInstance<ICommandAuditLog>(new RecordingAuditLog());
        modules.AddInstance<ILogger>(SilentLogger.Create());

        using var packet = modules.GenerateModulePacket(null);

        // Building the instanced modules builds the MCP server, which needs the gateway, which needs the
        // registry, the runner, the policy and the log.
        var server = Assert.Single(packet.GetInstances<ICommandServer>());
        Assert.IsType<McpCommandServer>(server);
        Assert.Equal(["echo", "help", "list"],
            packet.GetSingleton<ICommandGateway>().List(CommandCaller.Console).Select(command => command.Descriptor.Name));
    }
}

/// <summary>A logger that discards everything, for tests that need one but do not look at it.</summary>
public class SilentLogger : DispatchProxy
{
    public static ILogger Create()
    {
        return Create<ILogger, SilentLogger>();
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        return method!.ReturnType == typeof(bool) ? false : null;
    }
}

/// <summary>Keeps what is logged, one line for each message.</summary>
public class NotingLogger : DispatchProxy
{
    private readonly List<string> _lines = [];

    public static NotingLogger Create()
    {
        return (NotingLogger)(object)Create<ILogger, NotingLogger>();
    }

    public string[] Lines()
    {
        lock (_lines)
        {
            return [.. _lines];
        }
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        var values = args!.SkipWhile(value => value is not string).ToArray();
        if (values.Length > 0)
        {
            var line = string.Format((string)values[0], values.Length == 2 && values[1] is object[] all ? all : values[1..]);
            lock (_lines)
            {
                _lines.Add(line);
            }
        }

        return method!.ReturnType == typeof(bool) ? false : null;
    }
}
