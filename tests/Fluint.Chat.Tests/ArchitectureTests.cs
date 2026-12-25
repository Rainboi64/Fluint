//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.Chat;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>The rules that keep the chat made of replaceable parts.</summary>
public class ArchitectureTests
{
    private static IEnumerable<string> Folders([CallerFilePath] string file = "")
    {
        return Directory.GetDirectories(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src")), "Fluint.Chat*");
    }

    [Fact]
    public void ModulesReferenceOnlyTheLayerAndTakeWhatTheyNeedAsParameters()
    {
        Assert.NotEmpty(Folders());
        foreach (var folder in Folders())
        {
            var references = XDocument.Load(Assert.Single(Directory.GetFiles(folder, "*.csproj"))).Descendants("ProjectReference")
                .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));
            Assert.Equal(["Fluint.Layer"], references);
            foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            {
                Assert.DoesNotContain("GetSingleton<", File.ReadAllText(file));
            }
        }
    }

    [Fact]
    public void ModulesHaveNoStaticVariables()
    {
        using var program = new Program();
        Assert.NotNull(program.Chats);
        var assemblies = AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.GetName().Name is { } name && name.StartsWith("Fluint.Chat", StringComparison.Ordinal) && name != "Fluint.Chat.Tests").ToList();
        Assert.NotEmpty(assemblies);
        foreach (var type in assemblies.SelectMany(assembly => assembly.GetTypes()).Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute))))
        {
            Assert.All(type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly),
                field => Assert.True(field.IsLiteral || field.IsInitOnly, $"{type}.{field.Name} is a static variable."));
        }
    }

    [Fact]
    public void EveryComponentHasAName()
    {
        // Without one it would not be in the change stream, and whoever watches the world would miss it.
        var components = new[]
        {
            typeof(ChildOf), typeof(Player), typeof(Agent), typeof(Model), typeof(StopRequested), typeof(Message), typeof(Author), typeof(Attached), typeof(LookingAt),
            typeof(Answering), typeof(Cost), typeof(Failed), typeof(ToolCall), typeof(Writing), typeof(LevelChange), typeof(ChatFile)
        };
        Assert.All(components, type => Assert.StartsWith("chat.", type.GetCustomAttribute<Fluint.Layer.Ecs.ComponentAttribute>()!.Name));
        Assert.Equal(components.Length, typeof(ChatWorld).Assembly.GetExportedTypes().Count(type => type is { IsValueType: true, IsEnum: false, Namespace: "Fluint.Layer.Chat" }));
        Assert.All([typeof(IChats), typeof(IChatAgent)], type => Assert.NotNull(type.GetCustomAttribute<InitializationAttribute>()));
    }
}
