using Fluint.Layer.Graphics;

namespace Fluint.Layer.Graphics.Renderers;

[Initialization(InitializationMethod.Scoped)]
public interface IMeshRenderer : IRenderer, IModule
{
    ICamera Camera { get; set; }
}
