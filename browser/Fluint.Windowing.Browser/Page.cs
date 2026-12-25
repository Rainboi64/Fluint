//
// Page.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Runtime.InteropServices.JavaScript;

namespace Fluint.Windowing.Browser;

/// <summary>What the page does for the window. The other half is <c>window.js</c> of the program.</summary>
internal static partial class Page
{
    private const string Module = "fluint.window";

    /// <summary>Calls back in every frame from now on, with the time in milliseconds.</summary>
    [JSImport("start", Module)]
    public static partial void Start([JSMarshalAs<JSType.Function<JSType.Number>>] Action<double> frame);

    [JSImport("stop", Module)]
    public static partial void Stop();

    /// <summary>The size of the canvas in points.</summary>
    [JSImport("width", Module)]
    public static partial int Width();

    [JSImport("height", Module)]
    public static partial int Height();

    /// <summary>Pixels per point.</summary>
    [JSImport("scale", Module)]
    public static partial double Scale();

    [JSImport("screenWidth", Module)]
    public static partial int ScreenWidth();

    [JSImport("screenHeight", Module)]
    public static partial int ScreenHeight();

    [JSImport("title", Module)]
    public static partial void SetTitle(string title);

    /// <summary>Gives the canvas this many pixels.</summary>
    [JSImport("resize", Module)]
    public static partial void Resize(int width, int height);
}
