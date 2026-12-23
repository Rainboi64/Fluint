using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

public class CircularDependencyTests
{
    private const string N = "Fluint.Layer.Tests.";

    [Fact]
    public void SingletonCircle_ThrowsAndNamesTheWholeChain()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IFarm, Farm>();
        collection.MapSingleton<IChicken, Chicken>();
        collection.MapSingleton<IEgg, Egg>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.GetSingleton<IFarm>());

        Assert.Contains(
            $"Circular dependency: {N}IFarm ({N}Farm) -> {N}IChicken ({N}Chicken) -> {N}IEgg ({N}Egg) -> " +
            $"{N}IChicken ({N}Chicken).",
            exception.Message);
    }

    [Fact]
    public void SingletonCircleThroughConstructorBodies_IsAlsoCaught()
    {
        // Ping and Pong do not take each other as parameters. Each asks the packet from inside its constructor.
        var collection = Build.Collection();
        collection.MapSingleton<IPing, Ping>();
        collection.MapSingleton<IPong, Pong>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.GetSingleton<IPing>());

        Assert.Contains(
            $"Circular dependency: {N}IPing ({N}Ping) -> {N}IPong ({N}Pong) -> {N}IPing ({N}Ping).",
            exception.Message);
    }

    [Fact]
    public void TransientCircle_ThrowsInsteadOfOverflowingTheStack()
    {
        var collection = Build.Collection();
        collection.MapTransient<IYin, Yin>();
        collection.MapTransient<IYang, Yang>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateTransient<IYin>());

        Assert.Contains(
            $"Circular dependency: {N}IYin ({N}Yin) -> {N}IYang ({N}Yang) -> {N}IYin ({N}Yin).",
            exception.Message);
    }

    [Fact]
    public void RecursionThatStops_IsNotMistakenForACircle()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IDepthCounter, DepthCounter>();
        collection.MapTransient<ITreeNode, TreeNode>();
        using var packet = collection.GenerateModulePacket(null);

        var root = packet.CreateTransient<ITreeNode>();

        var depth = 0;
        for (var node = root; node is not null; node = node.Child)
        {
            depth++;
        }

        Assert.Equal(5, depth);
    }

    [Fact]
    public void RecursionThatNeverStops_HitsTheDepthLimitWithTheChain()
    {
        var collection = Build.Collection();
        collection.MapTransient<IRunaway, Runaway>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateTransient<IRunaway>());

        Assert.Contains("Probable circular dependency", exception.Message);
        Assert.Contains($"limit of {ModulePacket.MaxResolutionDepth}", exception.Message);
        Assert.Contains($"{N}IRunaway ({N}Runaway) -> {N}IRunaway ({N}Runaway)", exception.Message);
    }

    [Fact]
    public void AfterACircleError_ThePacketStillWorks()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IChicken, Chicken>();
        collection.MapSingleton<IEgg, Egg>();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        Assert.Throws<ModuleException>(() => packet.GetSingleton<IChicken>());

        // The failed attempt left nothing behind: no half-built singleton, no stale chain.
        Assert.NotNull(packet.GetSingleton<IPalette>());
        var again = Assert.Throws<ModuleException>(() => packet.GetSingleton<IEgg>());
        Assert.Contains($"Circular dependency: {N}IEgg ({N}Egg) -> {N}IChicken ({N}Chicken) -> {N}IEgg ({N}Egg).",
            again.Message);
    }
}
