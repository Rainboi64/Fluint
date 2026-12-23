using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Runtime;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>
///     The selector works from assembly attributes, so each test writes tiny DLLs that carry nothing else.
/// </summary>
public sealed class GraphicsBackendSelectorTests : IDisposable
{
    private static readonly string Here = OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsMacOS() ? "macos"
        : "linux";

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-backends-").FullName;
    private readonly string _suffix = Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows keeps loaded DLLs locked; the system cleans its temporary folder itself.
        }
    }

    [Fact]
    public void Without_a_request_the_highest_priority_wins()
    {
        var manifest = Manifest(Backend("Low", 1), Backend("High", 9), Plain("Other"));

        Assert.Equal("High", GraphicsBackendSelector.Select(manifest, null, _folder));
        Assert.Equal(["High", "Other"], Active(manifest));
    }

    [Fact]
    public void A_backend_for_another_system_is_never_the_default()
    {
        var manifest = Manifest(Backend("Foreign", 99, platform: "browser"), Backend("Native", 1, platform: Here));

        Assert.Equal("Native", GraphicsBackendSelector.Select(manifest, null, _folder));
    }

    [Theory]
    [InlineData("low")]
    [InlineData("OTHERNAME")]
    public void A_request_matches_name_or_alias_ignoring_case(string requested)
    {
        var manifest = Manifest(Backend("Low", 1, alias: "OtherName"), Backend("High", 9));

        Assert.Equal("Low", GraphicsBackendSelector.Select(manifest, requested, _folder));
        Assert.Equal(["Low"], Active(manifest));
    }

    [Fact]
    public void Only_the_support_code_of_the_chosen_family_stays_active()
    {
        var manifest = Manifest(Backend("A", 9, family: "FA"), Backend("B", 1, family: "FB"), Family("SupportA", "FA"),
            Family("SupportB", "FB"));

        GraphicsBackendSelector.Select(manifest, "B", _folder);
        Assert.Equal(["B", "SupportB"], Active(manifest));
    }

    [Fact]
    public void A_backend_that_is_switched_off_is_not_a_candidate()
    {
        var manifest = Manifest(Backend("Low", 1), Backend("High", 9));
        manifest.DeactivateAssembly("High" + _suffix);

        Assert.Equal("Low", GraphicsBackendSelector.Select(manifest, null, _folder));
    }

    [Fact]
    public void Impossible_requests_say_what_is_available()
    {
        var unknown = Assert.Throws<ModuleException>(() =>
            GraphicsBackendSelector.Select(Manifest(Backend("Low", 1)), "nope", _folder));
        Assert.Contains("Low", unknown.Message);

        var foreign = Assert.Throws<ModuleException>(() => GraphicsBackendSelector.Select(
            Manifest(Backend("Far", 1, platform: "browser"), Backend("Near", 1)), "Far", _folder));
        Assert.Contains("Near", foreign.Message);
    }

    [Fact]
    public void A_manifest_without_backends_is_left_alone()
    {
        var manifest = Manifest(Plain("Other"));

        Assert.Null(GraphicsBackendSelector.Select(manifest, null, _folder));
        Assert.Equal(["Other"], Active(manifest));
        Assert.Throws<ModuleException>(() => GraphicsBackendSelector.Select(manifest, "GL33", _folder));
    }

    private string[] Active(ModuleManifest manifest)
    {
        return manifest.ActiveModules().Select(pair => pair.Implementation).Order(StringComparer.Ordinal).ToArray();
    }

    private static ModuleManifest Manifest(params ModulePair[] modules)
    {
        return new ModuleManifest(modules);
    }

    private ModulePair Backend(string name, int priority, string family = null, string platform = null,
        string alias = null)
    {
        var type = typeof(GraphicsBackendAttribute);
        return Write(name, new CustomAttributeBuilder(type.GetConstructor([typeof(string)])!, [name],
            [
                type.GetProperty(nameof(GraphicsBackendAttribute.Priority))!,
                type.GetProperty(nameof(GraphicsBackendAttribute.Family))!,
                type.GetProperty(nameof(GraphicsBackendAttribute.Platforms))!,
                type.GetProperty(nameof(GraphicsBackendAttribute.Aliases))!
            ],
            [
                priority, family, platform == null ? Array.Empty<string>() : new[] { platform },
                alias == null ? Array.Empty<string>() : new[] { alias }
            ]));
    }

    private ModulePair Family(string name, string family)
    {
        return Write(name, new CustomAttributeBuilder(
            typeof(GraphicsBackendFamilyAttribute).GetConstructor([typeof(string)])!, [family]));
    }

    private ModulePair Plain(string name)
    {
        return Write(name, null);
    }

    private ModulePair Write(string name, CustomAttributeBuilder attribute)
    {
        // The runtime loads one assembly per name and process, so every test gets names of its own.
        var assemblyName = name + _suffix;
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(assemblyName), typeof(object).Assembly,
            attribute == null ? null : [attribute]);
        assembly.DefineDynamicModule(assemblyName);
        assembly.Save(Path.Combine(_folder, assemblyName + ".dll"));

        return new ModulePair("IAnything", name, assemblyName, assemblyName + ".dll",
            InitializationMethod.Transient);
    }
}
