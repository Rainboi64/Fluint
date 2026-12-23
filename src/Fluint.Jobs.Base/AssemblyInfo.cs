//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Modularity;

[assembly: ModuleSwap(SwapLevel.RestartRequired, "it runs the main thread's queue, which every swap goes through")]
