//
// WebGLShapes.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Runtime.InteropServices;

namespace Fluint.Graphics.API.WebGL;

/// <summary>
///     One function of every shape that <see cref="GLCommon.GL" /> calls: which kinds of numbers go in, and what comes out. Nobody calls these.
/// </summary>
/// <remarks>
///     In a page .NET can only call native functions of a shape that it knew when the program was built, and it learns them from
///     declarations like these. A shape that is missing ends the program with <c>cookie</c> or <c>trampoline</c> in the message. To the
///     page a pointer, a name and a truth value are all the same: an <c>int</c>.
/// </remarks>
internal static class WebGLShapes
{
    private const string Library = "fluint_webgl";

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_0")]
    private static extern int Shape0();

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_1")]
    private static extern int Shape1(int a);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_2")]
    private static extern int Shape2(int a, int b);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_3")]
    private static extern void Shape3(double a);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_4")]
    private static extern void Shape4(float a);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_5")]
    private static extern void Shape5(int a);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_6")]
    private static extern void Shape6(float a, float b);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_7")]
    private static extern void Shape7(int a, int b);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_8")]
    private static extern void Shape8(int a, int b, float c);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_9")]
    private static extern void Shape9(int a, int b, int c);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_10")]
    private static extern void Shape10(float a, float b, float c, float d);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_11")]
    private static extern void Shape11(int a, int b, int c, int d);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_12")]
    private static extern void Shape12(int a, int b, int c, int d, int e);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_13")]
    private static extern void Shape13(int a, int b, int c, int d, int e, int f);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_14")]
    private static extern void Shape14(int a, int b, int c, int d, int e, int f, int g);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_15")]
    private static extern void Shape15(int a, int b, int c, int d, int e, int f, int g, int h, int i);

    [DllImport(Library, EntryPoint = "fluint_webgl_shape_16")]
    private static extern void Shape16(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j);
}
