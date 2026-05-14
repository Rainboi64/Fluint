using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GL33;

public class GL33BufferTexture : IBufferTexture
{
    private int _bufferHandle;
    private int _textureHandle;

    public GL33BufferTexture()
    {
        GL.GenBuffers(1, out _bufferHandle);
        GL.GenTextures(1, out _textureHandle);
    }

    public int TextureHandle => _textureHandle;

    public void UpdateData<T>(T[] data, int count) where T : struct
    {
        int size = count * Marshal.SizeOf<T>();
        GL.BindBuffer(BufferTarget.TextureBuffer, _bufferHandle);
        GL.BufferData(BufferTarget.TextureBuffer, size, data, BufferUsageHint.DynamicDraw);
        GL.BindTexture(TextureTarget.TextureBuffer, _textureHandle);
        GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32f, _bufferHandle);
        GL.BindTexture(TextureTarget.TextureBuffer, 0);
        GL.BindBuffer(BufferTarget.TextureBuffer, 0);
    }

    public void Dispose()
    {
        GL.DeleteBuffers(1, ref _bufferHandle);
        GL.DeleteTextures(1, ref _textureHandle);
    }
}
