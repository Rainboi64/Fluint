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

    /// <summary>What was done with mouse, keys and fingers since the last time. See <see cref="PageEvents" />.</summary>
    [JSImport("takeEvents", Module)]
    public static partial double[] TakeEvents();

    /// <summary>Whether something would be lost when the page is closed, so that the browser asks first.</summary>
    [JSImport("askBeforeLeaving", Module)]
    public static partial void AskBeforeLeaving(bool asks);

    /// <summary>Gives the browser something to paste elsewhere.</summary>
    [JSImport("copy", Module)]
    public static partial void Copy(string text);

    /// <summary>What was copied or pasted last.</summary>
    [JSImport("pasted", Module)]
    public static partial string Pasted();

    /// <summary>Hides the pointer and lets it stay where it is, or lets it go.</summary>
    [JSImport("holdPointer", Module)]
    public static partial void HoldPointer(bool isHeld);
}
