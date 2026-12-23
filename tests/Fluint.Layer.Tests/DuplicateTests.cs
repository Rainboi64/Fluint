using System.Linq;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>Several classes registered for one interface.</summary>
public class DuplicateTests
{
    private const string N = "Fluint.Layer.Tests.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheWinnerDoesNotDependOnRegistrationOrder(bool loudFirst)
    {
        // The old loader kept whichever was registered last, which depended on the order DLLs were found in.
        var collection = Build.Collection();

        if (loudFirst)
        {
            collection.MapSingleton<INotifier, LoudNotifier>();
            collection.MapSingleton<INotifier, QuietNotifier>();
        }
        else
        {
            collection.MapSingleton<INotifier, QuietNotifier>();
            collection.MapSingleton<INotifier, LoudNotifier>();
        }

        using var packet = collection.GenerateModulePacket(null);

        Assert.IsType<LoudNotifier>(packet.GetSingleton<INotifier>()); // "Loud" sorts before "Quiet"
    }

    [Fact]
    public void ADuplicateIsReported_WithEveryCandidateByName()
    {
        var collection = Build.Collection();
        collection.MapSingleton<INotifier, QuietNotifier>();
        collection.MapSingleton<INotifier, LoudNotifier>();

        var conflict = Assert.Single(collection.Conflicts);

        Assert.Equal(typeof(INotifier), conflict.Abstraction);
        Assert.Equal(typeof(LoudNotifier), conflict.Chosen);
        Assert.Equal([typeof(QuietNotifier)], conflict.Ignored);

        var message = conflict.ToString();
        Assert.Contains($"2 active modules implement {N}INotifier", message);
        Assert.Contains($"{N}LoudNotifier [Fluint.Layer.Tests]", message);
        Assert.Contains($"{N}QuietNotifier [Fluint.Layer.Tests]", message);
        Assert.Contains($"Using {N}LoudNotifier", message);
        Assert.Contains("SetPreferredImplementation", message);
    }

    [Fact]
    public void APublicClassBeatsANonPublicOne_EvenIfItSortsLater()
    {
        var collection = Build.Collection();
        collection.MapSingleton(typeof(INotifier), typeof(AardvarkNotifier)); // internal
        collection.MapSingleton<INotifier, QuietNotifier>();
        collection.MapSingleton<INotifier, LoudNotifier>();

        var conflict = Assert.Single(collection.Conflicts);

        Assert.Equal(typeof(LoudNotifier), conflict.Chosen);
        Assert.Equal([typeof(QuietNotifier), typeof(AardvarkNotifier)], conflict.Ignored);
    }

    [Fact]
    public void RegisteringTheSamePairTwice_IsNotAConflict()
    {
        var collection = Build.Collection();
        collection.MapSingleton<INotifier, LoudNotifier>();
        collection.MapSingleton<INotifier, LoudNotifier>();

        Assert.Empty(collection.Conflicts);
        Assert.Single(collection.Registrations, r => r.Abstraction == typeof(INotifier));
    }

    [Fact]
    public void InstancedClasses_AreNeverAConflict_AndAreCreatedOnceEach()
    {
        var collection = Build.Collection();
        collection.AddInstanced<AlphaPlugin>();
        collection.AddInstanced<BetaPlugin>();
        collection.AddInstanced<AlphaPlugin>(); // again: ignored
        using var packet = collection.GenerateModulePacket(null);

        var first = packet.GetInstances().ToArray();
        var second = packet.GetInstances().ToArray();

        Assert.Empty(collection.Conflicts);
        Assert.Equal([typeof(AlphaPlugin), typeof(BetaPlugin)], first.Select(module => module.GetType()));
        Assert.Same(first[0], second[0]);
        Assert.Same(first[1], second[1]);
        Assert.Equal(1, packet.GetSingleton<IEventLog>().Count("ctor:AlphaPlugin"));
    }
}
