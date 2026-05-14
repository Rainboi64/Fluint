using System;

namespace Fluint.Layer.Graphics.API;

[Initialization(InitializationMethod.Scoped)]
public interface IBufferTexture : IModule, IDisposable
{
    int TextureHandle { get; }
    void UpdateData<T>(T[] data, int count) where T : struct;
}
