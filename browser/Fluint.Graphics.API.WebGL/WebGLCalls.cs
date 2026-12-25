//
// WebGLCalls.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Runtime.InteropServices;

namespace Fluint.Graphics.API.WebGL;

/// <summary>What is linked into the program for this backend: <c>native/fluint_webgl.c</c>.</summary>
internal static partial class WebGLCalls
{
    private const string Library = "fluint_webgl";

    public static bool TryCreateContext(string canvas)
    {
        return Create(canvas) != 0;
    }

    /// <summary>Where a function of OpenGL is, or 0.</summary>
    [LibraryImport(Library, EntryPoint = "fluint_webgl_find", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint Find(string name);

    [LibraryImport(Library, EntryPoint = "fluint_webgl_create", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Create(string canvas);
}
