//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Modularity;

[assembly: ModuleSwap(SwapLevel.SubsystemRestart,
    "the window holds its input objects, and macOS keeps a callback into it")]
