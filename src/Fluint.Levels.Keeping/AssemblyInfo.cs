//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Modularity;

// Which copy belongs to which level is in the workspace, and that this program lives is known by its host. A new version only reads the levels once more.
[assembly: ModuleSwap(SwapLevel.Live)]
