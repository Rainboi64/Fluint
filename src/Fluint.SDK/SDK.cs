// 
// SDK.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.IO;
using Fluint.Layer;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Runtime;
using Fluint.Layer.SDK;
using Fluint.Storage;

namespace Fluint.SDK;

public class Sdk
{
    private const string BaseFileLocation = "moduleManifest.json";
    private const string VersionDetails = "pre-α 2022.5.1.00";

    public void Start()
    {
        var moduleDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, BaseFileLocation);
        var manifest = new StartupManifest(Environment.GetCommandLineArgs(), moduleDirectory, VersionDetails);

        // Opened by the host before any module is loaded; see Editor.Start for the same lines.
        using var storage = ApplicationDatabase.OpenOrRecover(null, aside => ConsoleHelper.WriteWarning(
            $"The state database was damaged and has been replaced by an empty one. The old file was kept as \"{aside}\"."));

        var manager = new InstanceManager(manifest, configureServices: services =>
        {
            storage.RegisterWith(services);
            LevelFileStore.RegisterWith(services, manifest.CommandLineArguments);
        });

        manager.CreateInstance<SdkInstance>();
        manager.StartAll();
    }
}