//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Modularity;

[assembly: ModuleSwap(SwapLevel.RestartRequired, "every command, also the one that swaps modules, is found and run by it")]
