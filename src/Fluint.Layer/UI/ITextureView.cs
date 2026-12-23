using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI;

[Initialization(InitializationMethod.Scoped)]
public interface ITextureView : IModule, IGuiComponent
{
    Vector2i Size
    {
        get;
        set;
    }

    ITexture Texture
    {
        get;
        set;
    }

    /// <summary>
    ///     Gives the window a close button. Off by default.
    /// </summary>
    bool Closable
    {
        get;
        set;
    }

    /// <summary>
    ///     False once the user has closed the window; set it back to true to show it again.
    /// </summary>
    bool IsOpen
    {
        get;
        set;
    }
}