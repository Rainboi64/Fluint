//
// IWindowCapture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Threading.Tasks;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Windowing;

/// <summary>Takes pictures of the editor window as the person sees it, panels and all.</summary>
/// <remarks>
///     Only the UI renderer has the picture, and only in the middle of a frame. So this is a meeting point: whoever wants a
///     picture asks and waits, and the renderer looks once per frame whether somebody does.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IWindowCapture : IModule
{
    /// <summary>Whether somebody waits for a picture. For the renderer.</summary>
    bool IsWanted
    {
        get;
    }

    /// <summary>
    ///     A picture of the next frame that is drawn. Callable from any thread. Do not block the main thread with it: that
    ///     is the one that draws.
    /// </summary>
    Task<WindowImage> CaptureAsync();

    /// <summary>Hands the picture to everybody who waits. For the renderer.</summary>
    void Deliver(WindowImage image);

    /// <summary>Tells everybody who waits that it did not work.</summary>
    void Fail(Exception reason);
}

/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Pixels">Four bytes per pixel: red, green, blue, alpha. The top row comes first.</param>
/// <param name="Scale">Pixels per window point: 2 on a Retina display.</param>
public sealed record WindowImage(int Width, int Height, byte[] Pixels, Vector2 Scale);
