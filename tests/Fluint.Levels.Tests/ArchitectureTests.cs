//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The rules that keep the core made of replaceable parts.</summary>
public class ArchitectureTests
{
    private static string Source([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src"));
    }

    [Fact]
    public void LevelModulesReferenceOnlyTheLayer()
    {
        var projects = Directory.GetDirectories(Source(), "Fluint.Levels.*").SelectMany(folder => Directory.GetFiles(folder, "*.csproj")).ToList();
        Assert.True(projects.Count >= 5);
        foreach (var project in projects)
        {
            var references = XDocument.Load(project).Descendants("ProjectReference")
                .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));
            Assert.Equal(["Fluint.Layer"], references);
        }
    }

    [Fact]
    public void BuiltModulesReferenceNoOtherModule()
    {
        foreach (var assembly in LoadedModules())
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference => reference.Name!.StartsWith("Fluint.", StringComparison.Ordinal) && reference.Name != "Fluint.Layer");
        }
    }

    [Fact]
    public void TheScannerFindsAnImplementationOfEveryContract()
    {
        using var host = new TestHost("base-scripts"); // What scripts calculate is in modules of its own.
        Assert.Empty(ModulesManager.LoadManifest(ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base-scripts"))).Conflicts);
        var contracts = typeof(LevelDocument).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace!.StartsWith("Fluint.Layer.Levels", StringComparison.Ordinal) && typeof(Fluint.Layer.IModule).IsAssignableFrom(type)
                           && type.Namespace != typeof(Fluint.Layer.Levels.Map.MapState).Namespace).ToList(); // The map editor has tests of its own.
        Assert.Contains(typeof(ILevelEditor), contracts);
        foreach (var contract in contracts)
        {
            var lifetime = contract.GetCustomAttribute<InitializationAttribute>();
            Assert.NotNull(lifetime);
            if (lifetime.InitializationMethod == InitializationMethod.Instanced)
            {
                Assert.NotEmpty((System.Collections.IEnumerable)typeof(ModulePacket).GetMethods().First(method => method is { Name: "GetInstances", IsGenericMethodDefinition: true })
                    .MakeGenericMethod(contract).Invoke(host.Packet, [])!);
            }
            else
            {
                Assert.NotNull(typeof(ModulePacket).GetMethods().First(method => method is { Name: "GetSingleton", IsGenericMethodDefinition: true } && method.GetParameters().Length == 0)
                    .MakeGenericMethod(contract).Invoke(host.Packet, []));
            }
        }
    }

    [Fact]
    public void AModuleFromOutsideAddsAnOperationAndAnExporter()
    {
        using var plain = new Level();
        Assert.Equal("unknown_operation", plain.Fail("""{"op": "create_pyramid", "min": [0,0,0], "max": [2,3,2]}""").Code);

        using var level = new Level(new TestHost("base-extended"));
        level.Do("""{"op": "create_pyramid", "min": [0,0,0], "max": [2,3,2], "name": "tip"}""");
        Assert.Equal(4, level.Check("tip").Volume!.Value, 4);
        Assert.Empty(level.Check("tip").Problems);
        var info = level.Host.Editor.GetOperations().Single(operation => operation.Name == "create_pyramid");
        Assert.Equal(["min", "max", "name"], info.Parameters.Select(parameter => parameter.Name));
        level.Host.Editor.Undo(level.Session);
        Assert.Empty(level.Document.Objects());
        level.Host.Editor.Redo(level.Session);

        Assert.Contains(level.Host.Export.GetFormats(), format => format.Name == "names");
        Assert.Equal("tip", System.Text.Encoding.UTF8.GetString(level.Host.Export.Export(level.Document, "names").Files[0].Content));
    }

    [Fact]
    public void AnOpenDocumentSurvivesWhenAllModulesAreReplaced()
    {
        var first = new TestHost();
        var document = first.Documents.Create();
        var session = document.OpenSession("ann", LevelUserKind.Agent);
        first.Workspace.Documents.Add(document);
        var states = new List<string> { Level.State(document) };
        Do(first, """{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4]}""");
        Do(first, """{"op": "subtract", "min": [1,0,-1], "max": [2,2,1]}""");
        first.Editor.Begin(session, "in progress");
        Do(first, """{"op": "translate", "objects": ["room"], "by": [1,0,0]}""", false);

        // The program goes on; only the modules and their container are new. Even an open transaction carries over.
        first.Dispose();
        using var second = new TestHost("base-extended", first.Workspace);
        Assert.Same(document, second.Workspace.Documents[0]);
        Do(second, """{"op": "create_pyramid", "min": [0,3,0], "max": [4,5,4], "name": "roof"}""", false);
        second.Editor.Commit(session);
        states.Add(Level.State(document));
        Do(second, """{"op": "set_material", "objects": ["room"], "material": "brick"}""");

        // The pyramid's module is gone again; what it made can still be undone, because undo is data.
        second.Dispose();
        using var third = new TestHost(workspace: first.Workspace);
        for (var i = states.Count - 2; i >= 0; i--)
        {
            third.Editor.Undo(session);
            Assert.Equal(states[i], Level.State(document));
        }

        while (session.History.Redo.Count > 0)
        {
            Assert.Empty(third.Editor.Redo(session).Warnings);
        }

        Assert.Equal(states[^1], Level.State(document));

        void Do(TestHost host, string json, bool remember = true)
        {
            var result = host.Editor.ExecuteJson(session, json);
            Assert.True(result.Ok, result.Error?.Message);
            if (remember)
            {
                states.Add(Level.State(document));
            }
        }
    }

    [Fact]
    public void NothingInADocumentBelongsToAModule()
    {
        using var level = new Level(new TestHost("base-extended"));
        level.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")));
        level.Do("""[{"op": "create_pyramid", "min": [0,0,0], "max": [2,3,2]}, {"op": "clip", "objects": ["pillar"], "point": [4,1,4], "normal": [0,1,0]}]""");
        level.Host.Editor.Undo(level.Session);

        // Walk through every field that can be reached from the document and look at the types.
        var modules = LoadedModules().ToHashSet();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<object>([level.Document, level.Host.Workspace]);
        while (waiting.TryPop(out var item))
        {
            var type = item.GetType();
            if (!seen.Add(item) || type.IsPrimitive || item is string or Type or Pointer or Module or Assembly)
            {
                continue;
            }

            Assert.False(modules.Contains(type.Assembly), $"{type} is in the document.");
            if (item is Delegate method)
            {
                Assert.False(modules.Contains(method.Method.Module.Assembly), $"{method.Method} is in the document.");
            }

            if (item is Array array)
            {
                if (!type.GetElementType()!.IsPrimitive)
                {
                    foreach (var element in array)
                    {
                        Push(element);
                    }
                }

                continue;
            }

            for (var current = type; current != null; current = current.BaseType)
            {
                foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!field.FieldType.IsPointer && !field.FieldType.IsByRefLike)
                    {
                        Push(field.GetValue(item));
                    }
                }
            }
        }

        Assert.True(seen.Count > 500);

        void Push(object? value)
        {
            if (value != null)
            {
                waiting.Push(value);
            }
        }
    }

    [Fact]
    public void ModulesKeepNoState()
    {
        foreach (var type in LoadedModules().SelectMany(assembly => assembly.GetTypes()).Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute))))
        {
            // Constants and tables are fine; anything that can be assigned or filled later is not.
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Assert.True(field.IsLiteral || field.IsInitOnly, $"{type}.{field.Name} is a static variable.");
                Assert.False(typeof(System.Collections.IDictionary).IsAssignableFrom(field.FieldType), $"{type}.{field.Name} is a static cache.");
            }

            if (typeof(Fluint.Layer.IModule).IsAssignableFrom(type) && !type.IsInterface)
            {
                Assert.All(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), field =>
                    Assert.True(field.FieldType == typeof(ModulePacket) || field.FieldType == typeof(LevelWorkspace) || field.FieldType == typeof(TimeProvider) || IsForgetful(field.FieldType), $"{type}.{field.Name} is state in a module."));
            }
        }
    }

    // Another module, or something calculated that is kept only as long as somebody holds what it was calculated from.
    private static bool IsForgetful(Type type)
    {
        return type.IsInterface || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ConditionalWeakTable<,>)
               || type is { IsClass: true, IsNotPublic: true } && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).All(field => IsForgetful(field.FieldType));
    }

    [Fact]
    public void OnlyExtensionPointsAreLookedUpInThePacket()
    {
        foreach (var file in Directory.GetDirectories(Source(), "Fluint.Levels.*").SelectMany(folder => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
                     .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            Assert.DoesNotContain("GetSingleton<", File.ReadAllText(file)); // Take it as a constructor parameter instead.
        }
    }

    [Fact]
    public void RequestsAreTheSameWhetherTypedOrJson()
    {
        using var typed = new Level();
        using var json = new Level();
        foreach (var level in new[] { typed, json })
        {
            level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [2,2,2]}""");
        }

        typed.Host.Editor.Execute(typed.Session, new RotateRequest { Objects = ["box"], Degrees = 30, Axis = LevelAxis.Z });
        json.Do("""{"op": "rotate", "objects": ["box"], "degrees": 30, "axis": "z"}""");
        typed.Host.Editor.Execute(typed.Session, new MoveElementsRequest { Object = "box", Edges = [new SolidEdge(0, 1)], By = new(0, 0.5f, 0) });
        json.Do("""{"op": "move_elements", "object": "box", "edges": [[1, 0]], "by": [0, 0.5, 0]}""");
        Assert.Equal(typed.Solid("box"), json.Solid("box"));
    }

    private static IEnumerable<Assembly> LoadedModules()
    {
        TestHost.ManifestOf("base");
        TestHost.ManifestOf("base-extended");
        return AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.GetName().Name is { } name
                                                                         && name.StartsWith("Fluint.Levels.", StringComparison.Ordinal) && name != "Fluint.Levels.Tests");
    }
}
