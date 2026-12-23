//
// StartupTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>What the next start loads: stored versions, the last known good set, and the choices in the database.</summary>
public sealed class StartupTests : IDisposable
{
    private const string Shipped = "Test.Shipped";
    private static readonly string Base = Path.Combine(AppContext.BaseDirectory, InstanceManager.ModulesFolderName);

    public StartupTests()
    {
        Directory.CreateDirectory(Base);
    }

    public void Dispose()
    {
        Directory.Delete(Base, true);
    }

    private static string Part(string name, string type = "Part")
    {
        return $$"""public class {{type}} : IPart { public string Name => "{{name}}"; }""";
    }

    private static void Ship(string module, string source, bool live = true, params MetadataReference[] more)
    {
        File.WriteAllBytes(Path.Combine(Base, module + ".dll"),
            Lab.Compile(module, source, live, [.. Lab.AllReferences, .. more]));
    }

    private static string? PartName(Lab lab)
    {
        return lab.Packet.IsRegistered(typeof(IPart)) ? lab.Packet.CreateTransient<IPart>().Name : null;
    }

    [Fact]
    public void AShippedModule_CanBeReplaced_AndPutBack()
    {
        Ship(Shipped, Part("shipped"));
        using var lab = new Lab();
        Assert.Equal("shipped", PartName(lab));

        lab.Swap(Part("mine"), Shipped);
        Assert.Equal("mine", PartName(lab));

        Assert.True(lab.Swapper.Swap(Shipped, 0).Succeeded);
        Assert.Equal("shipped", PartName(lab));
    }

    [Fact]
    public void ASwap_IsStillThereAfterANormalRestart()
    {
        using var lab = new Lab();
        lab.Swap(Part("mine"));
        lab.Stop();

        lab.Start();

        Assert.Equal("mine", PartName(lab));
        Assert.Equal(1, lab.Swapper.Modules.Single(module => module.Name == Lab.Module).Version);
    }

    [Fact]
    public void ACrashAfterASwap_StartsWithTheLastSetThatWorked()
    {
        using var lab = new Lab();
        lab.Swap(Part("good"));
        lab.Stop();
        lab.Start();
        lab.Swap(Part("bad"));
        lab.Crash();

        lab.Start();

        Assert.Equal("good", PartName(lab));
        Assert.Contains(lab.Database.ModuleHistory.GetLog(5), entry => entry.Action == "recover");
    }

    [Fact]
    public void ACrashWithoutASwap_ChangesNothing()
    {
        using var lab = new Lab();
        lab.Swap(Part("good"));
        lab.Stop();
        lab.Start();
        lab.Crash();

        lab.Start();

        Assert.Equal("good", PartName(lab));
        Assert.DoesNotContain(lab.Database.ModuleHistory.GetLog(5), entry => entry.Action == "recover");
    }

    [Fact]
    public void SafeMode_IgnoresSwapsAndChoices_ButKeepsThem()
    {
        Ship(Shipped, Part("shipped"));
        using var lab = new Lab();
        lab.Swap(Part("mine"), Shipped);
        lab.Database.ModuleOverrides.SetAssemblyDisabled(Shipped, true);
        lab.Stop();

        lab.Start(HotSwapOptions.SafeModeArgument);
        Assert.Equal("shipped", PartName(lab));
        Assert.False(lab.Swapper.Enabled);
        lab.Stop();

        lab.Start();
        Assert.Null(PartName(lab));
        lab.Database.ModuleOverrides.SetAssemblyDisabled(Shipped, false);
        lab.Stop();
        lab.Start();
        Assert.Equal("mine", PartName(lab));
    }

    [Fact]
    public void AStoredVersionThatIsDamaged_FallsBackToTheShippedOne()
    {
        Ship(Shipped, Part("shipped"));
        using var lab = new Lab();
        lab.Swap(Part("mine"), Shipped);
        lab.Stop();
        File.WriteAllText(Directory.GetFiles(lab.Source, "Test.Shipped.dll", SearchOption.AllDirectories).Single(), "x");

        lab.Start();

        Assert.Equal("shipped", PartName(lab));
        Assert.Contains(lab.Database.ModuleHistory.GetLog(5), entry => entry.Action == "fall-back");
    }

    [Fact]
    public void ThePreferredImplementation_Wins_WithoutAWarning()
    {
        Ship(Shipped, Part("a", "APart") + Part("b", "BPart"));
        using var lab = new Lab();
        Assert.Equal("a", PartName(lab)); // alphabetical
        lab.Database.ModuleOverrides.SetPreferredImplementation(typeof(IPart).FullName!, "BPart");
        lab.Stop();

        var output = Console.Out;
        using var text = new StringWriter();
        Console.SetOut(text);
        try
        {
            lab.Start();
        }
        finally
        {
            Console.SetOut(output);
        }

        Assert.Equal("b", PartName(lab));
        Assert.DoesNotContain("conflict", text.ToString());
    }

    [Fact]
    public void TheOldManifestFile_IsImportedOnce()
    {
        Ship(Shipped, Part("a", "APart") + Part("b", "BPart"));
        Ship("Test.Off", "public class Tool : ITool { public string Name => \"off\"; }");
        using var lab = new Lab();
        lab.Stop();
        var path = Path.Combine(lab.Folder, "moduleManifest.json");
        const string manifest = """
                                {
                                  // written by an older Fluint
                                  "Modules": [ { "Implementation": "APart", "Active": false }, { "Implementation": "BPart", "Active": true } ],
                                  "InactiveAssemblies": [ "Test.Off" ],
                                }
                                """;
        File.WriteAllText(path, manifest);

        lab.Start();

        Assert.Equal("b", PartName(lab));
        Assert.DoesNotContain(lab.Packet.GetInstances(), module => module is ITool);
        Assert.True(lab.Database.ModuleOverrides.IsAssemblyDisabled("Test.Off"));
        Assert.False(File.Exists(path));

        // The user switches it on again; a leftover file must not undo that.
        lab.Database.ModuleOverrides.SetAssemblyDisabled("Test.Off", false);
        lab.Stop();
        File.WriteAllText(path, manifest);
        lab.Start();
        Assert.Contains(lab.Packet.GetInstances(), module => module is ITool);
    }

    [Fact]
    public void ModulesThatShareCode_NeedARestart_EvenIfTheySayTheyAreLive()
    {
        const string library = "public class Helper { public static string Name => \"shared\"; }"
                               + "public class Tool : ITool { public string Name => \"library\"; }";
        Ship("Test.Library", library);
        Ship("Test.User", "public class Part : IPart { public string Name => Helper.Name; }", true,
            MetadataReference.CreateFromFile(Path.Combine(Base, "Test.Library.dll")));
        using var lab = new Lab();

        Assert.Equal("shared", PartName(lab));
        foreach (var name in (string[])["Test.Library", "Test.User"])
        {
            var info = lab.Swapper.Modules.Single(module => module.Name == name);
            Assert.Equal(SwapLevel.RestartRequired, info.Level);
            Assert.Contains("shares code directly with", info.Reason);
        }
    }

    [Fact]
    public void WithoutTheArgument_NothingCanBeSwapped()
    {
        using var lab = new Lab();
        lab.Stop();
        using var database = Fluint.Storage.ApplicationDatabase.Open(Path.Combine(lab.Folder, "state.db"));
        var manager = new InstanceManager(new Layer.StartupManifest(["app"], "", "test"),
            configureServices: database.RegisterWith);
        var packet = manager.Instances[manager.CreateInstance<Lab.TestRuntime>()].Packet;

        var report = packet.Resolve<IModuleSwapper>().Swap(Lab.Module, 1);

        Assert.False(report.Succeeded);
        Assert.Contains("Hot swapping is off", report.Error);
        Assert.False(packet.IsRegistered(typeof(ModuleStore)));
    }

    [Fact]
    public void ASecondProgramOnTheSameFolder_DoesNotSwap()
    {
        using var lab = new Lab();
        using var database = Fluint.Storage.ApplicationDatabase.Open(Path.Combine(lab.Folder, "other.db"));

        var exception = Assert.Throws<ModuleException>(() => ModuleStore.Open(lab.Source, database.ModuleHistory));

        Assert.Contains("already hot swapping", exception.Message);
    }

    [Theory]
    [InlineData("../evil", "a.cs")]
    [InlineData("a/b", "a.cs")]
    [InlineData(".fluint", "a.cs")]
    [InlineData("", "a.cs")]
    [InlineData("Good", "../Other/a.cs")]
    [InlineData("Good", "../Good.Evil/a.cs")]
    [InlineData("Good", "/etc/passwd")]
    [InlineData("Good", "link/a.cs")]
    public void PathsOutsideTheFolder_AreRefused(string module, string file)
    {
        using var lab = new Lab();
        Directory.CreateDirectory(Path.Combine(lab.Source, "Good"));
        Directory.CreateSymbolicLink(Path.Combine(lab.Source, "Good", "link"), lab.Folder);

        Assert.Throws<ModuleException>(() => lab.Store.GetSourceFile(module, file));
    }

    [Fact]
    public void AVersionThatIsALink_IsNotLoaded()
    {
        using var lab = new Lab();
        var version = lab.Add(Part("mine"));
        var folder = Path.GetDirectoryName(Directory.GetFiles(lab.Source, "Test.Module.dll", SearchOption.AllDirectories).Single())!;
        var elsewhere = Path.Combine(lab.Folder, "elsewhere");
        Directory.Move(folder, elsewhere);
        Directory.CreateSymbolicLink(folder, elsewhere);

        Assert.False(lab.Swapper.Swap(Lab.Module, version).Succeeded);
    }

    [Fact]
    public void AddingTheSameBuildTwice_GivesTheSameVersion()
    {
        using var lab = new Lab();
        var files = new Dictionary<string, byte[]> { [Lab.Module + ".dll"] = [1, 2, 3] };

        Assert.Equal(lab.Store.AddVersion(Lab.Module, files), lab.Store.AddVersion(Lab.Module, files));
        files["notes.txt"] = [4];
        Assert.Equal(2, lab.Store.AddVersion(Lab.Module, files));
    }
}
