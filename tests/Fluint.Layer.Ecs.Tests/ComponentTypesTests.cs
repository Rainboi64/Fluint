using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class ComponentTypesTests
{
    // Types used by exactly one test each, because the catalogue is process-wide and remembers them.

    public record struct ExplicitlyNamed(int Value);

    public record struct NamedTwice(int Value);

    public record struct TakenNameFirst(int Value);

    public record struct TakenNameSecond(int Value);

    public record struct UsedBeforeNaming(int Value);

    [Component("test.types.duplicate")]
    public record struct DuplicateA(int Value);

    [Component("test.types.duplicate")]
    public record struct DuplicateB(int Value);

    [Component("test.types.attribute-vs-explicit")]
    public record struct AttributeNamed(int Value);

    [Fact]
    public void AttributeName_IsFoundWithoutAnySetup()
    {
        Assert.True(ComponentTypes.TryGetName(typeof(Position), out var name));
        Assert.Equal("test.position", name);
        Assert.Equal("test.position", new Registry().Pool<Position>().Name);

        Assert.True(ComponentTypes.TryGetType("test.position", out var type));
        Assert.Equal(typeof(Position), type);
    }

    [Fact]
    public void TypesWithoutAName_AreRuntimeOnly()
    {
        Assert.False(ComponentTypes.TryGetName(typeof(Scratch), out _));
        Assert.Null(new Registry().Pool<Scratch>().Name);
        Assert.False(ComponentTypes.TryGetType("no.such.component", out _));
        Assert.False(ComponentTypes.TryGetName(typeof(string), out _)); // not a struct: cannot be a component
    }

    [Fact]
    public void ExplicitRegistration_Works_AndRepeatingItIsHarmless()
    {
        ComponentTypes.Register<ExplicitlyNamed>("test.types.explicit");
        ComponentTypes.Register<ExplicitlyNamed>("test.types.explicit");
        ComponentTypes.Register(typeof(ExplicitlyNamed), "test.types.explicit");

        Assert.True(ComponentTypes.TryGetType("test.types.explicit", out var type));
        Assert.Equal(typeof(ExplicitlyNamed), type);

        // It now takes part in change records like an attributed type.
        var registry = new Registry(peerId: 1);
        using var recorder = new ChangeRecorder(registry);
        registry.Add(registry.Create(), new ExplicitlyNamed(5));
        Assert.Equal("test.types.explicit", recorder.Changes[1].TypeName);
    }

    [Fact]
    public void ATypeCannotHaveTwoNames_AndANameCannotHaveTwoTypes()
    {
        ComponentTypes.Register<NamedTwice>("test.types.first-name");
        Assert.Throws<InvalidOperationException>(() => ComponentTypes.Register<NamedTwice>("test.types.second-name"));
        Assert.Throws<InvalidOperationException>(() =>
            ComponentTypes.Register<AttributeNamed>("test.types.not-the-attribute-name"));

        ComponentTypes.Register<TakenNameFirst>("test.types.taken");
        var exception = Assert.Throws<InvalidOperationException>(() =>
            ComponentTypes.Register<TakenNameSecond>("test.types.taken"));
        Assert.Contains(nameof(TakenNameFirst), exception.Message);

        Assert.Throws<ArgumentException>(() => ComponentTypes.Register<TakenNameSecond>(" "));
        Assert.Throws<ArgumentException>(() => ComponentTypes.Register(typeof(string), "test.types.string"));
    }

    [Fact]
    public void TwoAttributedTypesWithTheSameName_AreRejectedWhenTheSecondIsFirstUsed()
    {
        var registry = new Registry();
        registry.Pool<DuplicateA>();

        // The failure surfaces from the type's static constructor the first time the type is touched.
        var exception = Assert.ThrowsAny<Exception>(() => registry.Pool<DuplicateB>());
        var root = exception.GetBaseException();
        Assert.IsType<InvalidOperationException>(root);
        Assert.Contains("test.types.duplicate", root.Message);
    }

    [Fact]
    public void NamingATypeAfterARegistryStoredIt_IsRefused()
    {
        // Until now its changes were not recorded. Naming it now would make later records refer to
        // components that other peers and the save file never heard of.
        new Registry().Pool<UsedBeforeNaming>();

        Assert.Throws<InvalidOperationException>(() => ComponentTypes.Register<UsedBeforeNaming>("test.types.late"));
    }

    // ---- A type defined in an assembly that is loaded at run time, like a module DLL ----------------------------

    private static Assembly LoadExternalModule()
    {
        // The same call ModulesManager uses for module DLLs. This test project has no compile-time reference
        // to the assembly, so everything below goes through names and System.Type.
        var path = Path.Combine(AppContext.BaseDirectory, "Fluint.Layer.Ecs.Tests.ExternalModule.dll");
        Assert.True(File.Exists(path), $"The external module was not copied next to the tests: {path}");
        return Assembly.LoadFrom(path);
    }

    private static object MakeExternalHealth(Type type, int current, int maximum)
    {
        var value = Activator.CreateInstance(type)!;
        type.GetField("Current")!.SetValue(value, current);
        type.GetField("Maximum")!.SetValue(value, maximum);
        return value;
    }

    [Fact]
    public void RegisterAssembly_FindsNamedStructsInARuntimeLoadedAssembly()
    {
        Assert.DoesNotContain(typeof(ComponentTypesTests).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == "Fluint.Layer.Ecs.Tests.ExternalModule");

        var module = LoadExternalModule();
        var count = ComponentTypes.RegisterAssembly(module);

        Assert.Equal(2, count); // Health and Label; not the unnamed struct, not the class
        Assert.Equal(2, ComponentTypes.RegisterAssembly(module)); // scanning again is harmless

        Assert.True(ComponentTypes.TryGetType("external.health", out var health));
        Assert.Same(module, health.Assembly);
        Assert.Equal("Health", health.Name);
        Assert.True(ComponentTypes.TryGetName(health, out var name));
        Assert.Equal("external.health", name);
        Assert.True(ComponentTypes.TryGetType("external.label", out _));
        Assert.False(ComponentTypes.TryGetName(module.GetTypes().Single(type => type.Name == "Unnamed"), out _));
    }

    [Fact]
    public void ComponentsOfARuntimeLoadedType_AreApplied_Recorded_Snapshotted_AndReplicated()
    {
        var module = LoadExternalModule();
        ComponentTypes.RegisterAssembly(module);
        Assert.True(ComponentTypes.TryGetType("external.health", out var healthType));
        Assert.True(ComponentTypes.TryGetType("external.label", out var labelType));
        var label = Activator.CreateInstance(labelType)!;
        labelType.GetField("Text")!.SetValue(label, "from a module");

        // A host that has never seen these types in source stores them through their names...
        var a = new Registry(peerId: 1);
        using var recorder = new ChangeRecorder(a);
        var id = a.GetStableId(a.Create());
        a.Apply(Change.ComponentAdded(id, "external.health", MakeExternalHealth(healthType, 5, 10)));
        a.Apply(Change.ComponentAdded(id, "external.label", label));
        a.Apply(Change.ComponentChanged(id, "external.health", MakeExternalHealth(healthType, 5, 10),
            MakeExternalHealth(healthType, 7, 10)));

        // ...the recorder sees them under their stable names, never under a CLR type name...
        Assert.Equal(new[] { null, "external.health", "external.label", "external.health" },
            recorder.Changes.Select(change => change.TypeName));
        Assert.Equal(MakeExternalHealth(healthType, 5, 10), recorder.Changes[3].OldValue);

        // ...another registry can replay them...
        var b = new Registry(peerId: 2);
        foreach (var change in recorder.Changes)
        {
            b.Apply(change);
        }

        // ...and a snapshot carries and restores them.
        var snapshot = a.TakeSnapshot();
        Assert.Equal(new[]
        {
            new ComponentRecord(id, "external.health", MakeExternalHealth(healthType, 7, 10)),
            new ComponentRecord(id, "external.label", label)
        }, snapshot.Components);
        TestHelpers.AssertSameContent(snapshot, b.TakeSnapshot());
        TestHelpers.AssertSameContent(snapshot, Registry.FromSnapshot(snapshot).TakeSnapshot());

        // A wrongly typed value is rejected instead of corrupting the pool.
        Assert.Throws<ArgumentException>(() => a.Apply(Change.ComponentAdded(id, "external.health", label)));
    }

    [Fact]
    public void AChangeNamingAnUnknownType_IsReportedNotGuessed()
    {
        var registry = new Registry(peerId: 1);
        var id = registry.GetStableId(registry.Create());
        var change = Change.ComponentAdded(id, "module.that.is.not.loaded", new Health(1));

        Assert.Equal(ApplyResult.UnknownComponentType, registry.TryApply(change));
        Assert.Throws<InvalidOperationException>(() => registry.Apply(change));
    }
}
