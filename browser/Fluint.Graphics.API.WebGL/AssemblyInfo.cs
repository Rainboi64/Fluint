//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Modularity;

[assembly: ModuleSwap(SwapLevel.SubsystemRestart, "the graphics device is an object of this module")]
[assembly: GraphicsBackend("WebGL2", Aliases = ["WebGL"], Family = "GL", Priority = 20, Platforms = ["BROWSER"])]
