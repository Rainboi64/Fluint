//
// IImageReader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.IO;

namespace Fluint.Layer.Graphics.API;

/// <summary>Turns the content of a picture file into pixels. It needs no graphics card, so any thread may do it.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IImageReader : IModule
{
    /// <summary>Whether a file with this name is a kind of picture that can be read.</summary>
    bool CanRead(string name);

    /// <summary>The pixels of a picture.</summary>
    /// <param name="file">The whole content of the file.</param>
    /// <param name="most">A picture that is wider or higher than this many pixels is made smaller, and keeps its shape.</param>
    /// <exception cref="InvalidDataException">It is damaged, too large, or not a picture.</exception>
    ImagePixels Read(byte[] file, int most = int.MaxValue);

    /// <summary>How many pixels a picture says it has. Costs nothing, because only the beginning of the file is looked at.</summary>
    /// <returns>Null when it is not a picture.</returns>
    (int Width, int Height)? Measure(byte[] file);
}

/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Data">Red, green, blue and alpha of each pixel, one byte each, from the top left. As <see cref="ITexture" /> takes it.</param>
public sealed record ImagePixels(int Width, int Height, byte[] Data);
