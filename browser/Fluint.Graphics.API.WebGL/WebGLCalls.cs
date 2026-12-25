//
// WebGLCalls.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using OpenTK;

namespace Fluint.Graphics.API.WebGL;

/// <summary>
///     Where OpenTK finds the functions of OpenGL in a page. They are linked into the program: see <c>native/fluint_webgl.c</c>.
/// </summary>
internal sealed partial class WebGLCalls : IBindingsContext
{
    private const string Library = "fluint_webgl";

    public static bool TryCreateContext(string canvas)
    {
        return Create(canvas) != 0;
    }

    public IntPtr GetProcAddress(string procName)
    {
        // The only one that is there under another name.
        return Find(procName == "glPolygonMode" ? "glPolygonModeWEBGL" : procName);
    }

    [LibraryImport(Library, EntryPoint = "fluint_webgl_create", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Create(string canvas);

    [LibraryImport(Library, EntryPoint = "fluint_webgl_find", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr Find(string name);
}
