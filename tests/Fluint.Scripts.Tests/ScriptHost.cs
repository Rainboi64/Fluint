//
// ScriptHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Runtime;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Storage;
using Xunit;

// Loading modules at the same time in several tests would only make them wait for each other.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Fluint.Scripts.Tests;

/// <summary>The scripts as the program sees them: found by scanning a folder of DLLs and reached through contracts only.</summary>
internal sealed class ScriptHost : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-scripts-").FullName;

    public ScriptHost()
    {
        var workspace = new LevelWorkspace(_folder);
        var modules = LoadedOnce.LoadManifest(Manifest.Value, configure: collection =>
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(workspace);
        });
        Packet = modules.GenerateModulePacket(null);
        workspace.Current = Packet.GetSingleton<ILevelDocuments>().Create();
        workspace.Documents.Add(workspace.Current);
    }

    public ModulePacket Packet { get; }

    public IProjectScripts Scripts => Packet.GetSingleton<IProjectScripts>();

    public IScriptFormat Format => Packet.GetSingleton<IScriptFormat>();

    public IVirtualFileSystem Project => Packet.GetSingleton<IVirtualFileSystem>();

    public static string[] SampleNames => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "samples"), "*.script").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal)];

    public static string Sample(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{name}.script"));
    }

    public void Dispose()
    {
        Packet.Dispose();
        Directory.Delete(_folder, true);
    }

    /// <summary>A script from its lines. The first one is left out when there is nothing to say.</summary>
    public ScriptDocument Read(string text)
    {
        return Format.Read("materials/test.script", Encoding.UTF8.GetBytes(WithHead(text)));
    }

    public void Write(string path, string text)
    {
        Project.Write(path, Encoding.UTF8.GetBytes(WithHead(text)));
    }

    /// <summary>What is wrong with a script, one line for each.</summary>
    public string Problems(string text)
    {
        return string.Join('\n', Scripts.Check("materials/test.script", Read(text)).Select(problem => $"{(problem.IsError ? "error" : "warning")} {problem.Box}: {problem.Message} {problem.Hint}"));
    }

    public CheckedScript Check(string text)
    {
        var script = Packet.GetSingleton<IScriptChecker>().Check("materials/test.script", Read(text), Scripts.Load, out var problems);
        Assert.True(script != null, string.Join('\n', problems));
        return script;
    }

    /// <summary>What a point looks like.</summary>
    public ScriptLook Look(string text, ScriptPoint point = default, PropertyMap? settings = null, Func<string, ImagePixels?>? imageOf = null)
    {
        var looks = new ScriptLook[1];
        Packet.GetSingleton<IScriptSurfaces>().Compile(Check(text), settings ?? PropertyMap.Empty, imageOf ?? (_ => null))([point], looks);
        return looks[0];
    }

    public ScriptShader? Shader(string text, out string problems)
    {
        var shader = Packet.GetSingleton<IScriptShaders>().Compile(Check(text), out var found);
        problems = string.Join('\n', found.Select(problem => $"{problem.Box}: {problem.Message} {problem.Hint}"));
        return shader;
    }

    private static string WithHead(string text)
    {
        return text.Contains("\"fluint_script\"", StringComparison.Ordinal) ? text : $"{{\"fluint_script\":1}}\n{text}";
    }
}
