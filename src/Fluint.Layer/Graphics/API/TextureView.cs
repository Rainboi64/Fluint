//
// TextureView.cs
//
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     One way of using a texture: as something a shader samples, as a colour render target or as a depth-stencil
///     target. Views are what the command list binds; the texture itself is only storage.
/// </summary>
public abstract class TextureView
{
    /// <summary>
    ///     A number that identifies this view for as long as the program runs. ImGui remembers textures as plain
    ///     numbers, so this is what is passed to <c>ImGui.Image</c>; the UI renderer turns it back into the view.
    ///     <para>
    ///         It is not a GPU handle. Those are reused once an object is deleted, so an old one can silently point
    ///         at something else; an id is never given out twice, and looking up a dead one simply finds nothing.
    ///     </para>
    /// </summary>
    public nint Id
    {
        get;
        protected init;
    }

    public TextureViewType Type
    {
        get;
        protected init;
    }

    public int Width
    {
        get;
        protected init;
    }

    public int Height
    {
        get;
        protected init;
    }

    /// <summary>
    ///     How many samples a pixel has while it is drawn into, see <see cref="ITextureFactory.CreateRenderTarget" />.
    /// </summary>
    public int Samples
    {
        get;
        protected init;
    } = 1;
}
