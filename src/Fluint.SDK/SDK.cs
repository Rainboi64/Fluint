// 
// SDK.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.IO;
using Fluint.Layer;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Runtime;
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
        using var storage = ApplicationDatabase.OpenForHost(manifest.CommandLineArguments, ConsoleHelper.WriteWarning);

        InstanceManager Create()
        {
            return new InstanceManager(manifest, configureServices: services =>
            {
                storage.RegisterWith(services);
                LevelFileStore.RegisterWith(services, manifest.CommandLineArguments);
            });
        }

        // A second Fluint started this one to find out whether a new module version works.
        if (HotSwapOptions.IsTrial(manifest.CommandLineArguments))
        {
            ModuleTrial.RunAndExit(Create);
            return;
        }

        var manager = Create();

        manager.CreateInstance<SdkInstance>();
        manager.StartAll();
        manager.KillAll();
    }
}