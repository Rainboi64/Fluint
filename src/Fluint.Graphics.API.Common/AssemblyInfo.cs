using System.Runtime.CompilerServices;
using Fluint.Layer.Modularity;

[assembly: InternalsVisibleTo("Fluint.Graphics.API.GLCommon")]
[assembly: InternalsVisibleTo("Fluint.Graphics.API.Metal")]
[assembly: InternalsVisibleTo("Fluint.Graphics.API.VK")]
[assembly: ModuleSwap(SwapLevel.SubsystemRestart, "every graphics backend is built on it")]
