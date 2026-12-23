using Fluint.Layer.Graphics.API;
using Fluint.Layer.Modularity;

// Modules shared by the OpenGL backends (window, input, UI renderer, factory). They are only meaningful together
// with one backend of the "GL" family; see GraphicsBackendAttribute.
[assembly: GraphicsBackendFamily("GL")]

[assembly: ModuleSwap(SwapLevel.SubsystemRestart, "the window and every graphics resource belong to it")]
