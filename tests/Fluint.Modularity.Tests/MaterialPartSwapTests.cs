//
// MaterialPartSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Levels.Editor;
using Fluint.Tasks.Base;
using Fluint.VirtualFileSystem.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>
///     A module that adds a part to materials comes, is replaced and goes while Fluint runs. <see cref="Lab.Swap" /> also checks
///     that the old version leaves the memory.
/// </summary>
public sealed class MaterialPartSwapTests : IDisposable
{
    private const string Path = "materials/wood.material";

    private readonly Lab _lab = new();
    private readonly Materials _materials;
    private readonly FolderFileSystem _project;

    public MaterialPartSwapTests()
    {
        var workspace = new LevelWorkspace(System.IO.Path.Combine(_lab.Folder, "project"));
        _project = new FolderFileSystem(workspace, _lab.Packet, new Background());
        _materials = new Materials(workspace, _project);
    }

    public void Dispose()
    {
        if (ComponentTypes.WithPrefix(MaterialPartAttribute.Prefix).Count > 1)
        {
            _lab.Swapper.Swap(Lab.Module, 0); // The names of parts are shared by the whole process.
        }

        _project.Dispose();
        _lab.Dispose();
    }

    private static string Module(string values, string part = "swapped")
    {
        return $$"""
                 [Fluint.Layer.Levels.Materials.MaterialPart("{{part}}", "For the tests.")]
                 public record struct Burnable({{values}});
                 public class Tool : ITool { public string Name => "{{part}}"; }
                 """;
    }

    private const string First = "[Fluint.Layer.Values.Value(\"How well it burns.\", Min = 0, Max = 1)] float Burns = 0.5f";

    private const string Second = First + ", [Fluint.Layer.Values.Value(\"How long.\", Min = 1)] int Seconds = 3";

    private string Text => File.ReadAllText(System.IO.Path.Combine(_lab.Folder, "project", Path));

    /// <summary>The part as the module would get it, but as text, so that nothing of the module stays with the test.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string? Component()
    {
        // What a module writes as wood.TryGet(out Burnable part). The test cannot name the struct.
        if (!ComponentTypes.TryGetType("material.swapped", out var type) || _materials.Find("wood") is not { } wood)
        {
            return null;
        }

        var arguments = new object?[] { null };
        return (bool)typeof(Material).GetMethod(nameof(Material.TryGet))!.MakeGenericMethod(type).Invoke(wood, arguments)! ? arguments[0]!.ToString() : null;
    }

    [Fact]
    public void PartsFollowTheirModule_AndTheFileStaysAsItIs()
    {
        const string text = "{\n  \"fluint_material\": 1,\n  \"swapped\": { \"burns\": 0.70, \"seconds\": 9 }\n}\n";
        _project.Write(Path, System.Text.Encoding.UTF8.GetBytes(text));
        Assert.Empty(_materials.Find("wood")!.Problems); // Nobody knows the part, which is no mistake.
        Assert.Equal(["surface", "matter", "settings"], _materials.Parts.Select(part => part.Name));
        Assert.Contains("0.70", _materials.Find("wood")!.Parts["swapped"]);

        // It comes. It does not know one of the values yet.
        _lab.Swap(Module(First));
        Assert.Equal("Burnable { Burns = 0.7 }", Component());
        Assert.Contains("seconds", Assert.Single(_materials.Find("wood")!.Problems));
        Assert.Equal(["surface", "matter", "settings", "swapped"], _materials.Parts.Select(part => part.Name));

        // It is replaced by one that does.
        _lab.Swap(Module(Second));
        Assert.Equal("Burnable { Burns = 0.7, Seconds = 9 }", Component());
        Assert.Empty(_materials.Find("wood")!.Problems);
        Assert.Equal(2, _materials.Parts[3].Values.Count);
        _materials.Set("wood", [new("swapped.seconds", "4")], "Ann");
        Assert.Equal("Burnable { Burns = 0.7, Seconds = 4 }", Component());

        // It goes, and what it wrote stays.
        var before = Text;
        var version = _materials.Version;
        var report = _lab.Swapper.Swap(Lab.Module, 0);
        Assert.True(report.Succeeded, report.ToString());
        Assert.True(report.Unload?.Collected != false, report.ToString());
        Assert.NotEqual(version, _materials.Version);
        Assert.Null(Component());
        Assert.Equal(["surface", "matter", "settings"], _materials.Parts.Select(part => part.Name));
        Assert.Contains("0.70", _materials.Find("wood")!.Parts["swapped"]);
        _materials.Set("wood", [new("surface.width", "2")], "Ann");
        Assert.Contains("\"burns\": 0.70,\n    \"seconds\": 4", Text);
        Assert.StartsWith(before[..20], Text);

        // And comes back.
        _lab.Swap(Module(Second));
        Assert.Equal("Burnable { Burns = 0.7, Seconds = 4 }", Component());
    }

    [Fact]
    public void AVersionThatRenamesThePart_IsNotRefused()
    {
        _lab.Swap(Module(First));
        _materials.Make(new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<System.Collections.Generic.KeyValuePair<string, string>>>
        {
            ["wood"] = [new("swapped.burns", "1")]
        }, "Ann");
        Assert.NotNull(Component());

        // In a level this would be refused, because it would lose values. Here they are in the file.
        _lab.Swap(Module(First, "renamed"));
        Assert.Null(Component());
        Assert.Contains("1", _materials.Find("wood")!.Parts["swapped"]);
    }

    [Fact]
    public void AVersionThatFails_LeavesThePartsAsTheyWere()
    {
        _lab.Swap(Module(First));
        _project.Write(Path, "{\"fluint_material\": 1, \"swapped\": {\"burns\": 1}}"u8.ToArray());
        Assert.Equal("Burnable { Burns = 1 }", Component());

        var report = _lab.Swapper.Swap(Lab.Module, _lab.Add(Module(Second) + " [Component(\"fluint.name\")] public struct Clash { public int X; }"));
        Assert.False(report.Succeeded);

        Assert.Equal("Burnable { Burns = 1 }", Component());
        Assert.All(_lab.Swapper.CheckUnloads(), unload => Assert.True(unload.Collected));
    }

    [Fact]
    public void AMistakeInThePart_IsExplainedAndBreaksNothing()
    {
        _project.Write(Path, "{\"fluint_material\": 1, \"surface\": {\"color\": \"#112233\"}, \"swapped\": {\"burns\": 1}}"u8.ToArray());
        _lab.Swap(Module("[Fluint.Layer.Values.Value(\"X.\", Min = 5, Max = 1)] float Burns = 0"));

        Assert.Contains("limits that leave nothing", _materials.Parts.Single(part => part.Name == "swapped").Problem);
        Assert.Contains("cannot be used", Assert.Single(_materials.Find("wood")!.Problems));
        Assert.Equal(new MaterialColor(0x11, 0x22, 0x33), _materials.Find("wood")!.Surface.Color);
        Assert.Contains("cannot be used", Assert.Throws<LevelEditException>(() => _materials.Set("wood", [new("swapped.burns", "1")], "Ann")).Message);
    }
}
