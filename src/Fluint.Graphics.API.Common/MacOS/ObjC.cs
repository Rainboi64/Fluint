//
// ObjC.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;

namespace Fluint.Graphics.API.Common.MacOS;

/// <summary>
///     The few Objective-C calls needed on macOS: object lifetime for the Metal backend, putting a Metal layer
///     into the window, which is what both Metal and Vulkan draw into there, and what <see cref="OpenPanel" /> needs.
///     <para>
///         Objective-C counts references. A method whose name starts with <c>new</c> or <c>alloc</c> returns an
///         object the caller owns and has to release. Anything else returns an object that is released when the
///         surrounding autorelease pool ends, unless the caller retains it first.
///     </para>
/// </summary>
internal static partial class ObjC
{
    private const string Runtime = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    public struct CGSize
    {
        public double Width;
        public double Height;
    }

    [LibraryImport(Runtime, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint GetClass(string name);

    [LibraryImport(Runtime, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint GetSelector(string name);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    public static partial nint SendForPointer(nint receiver, nint selector);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    public static partial nint SendForPointer(nint receiver, nint selector, nint argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SendForPointer(nint receiver, nint selector, string argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial double SendForDouble(nint receiver, nint selector);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    public static partial void Send(nint receiver, nint selector, nint argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void Send(nint receiver, nint selector, double argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void Send(nint receiver, nint selector, CGSize argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    public static partial void Send(nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool argument);

    [LibraryImport(Runtime, EntryPoint = "objc_retain")]
    public static partial nint Retain(nint instance);

    [LibraryImport(Runtime, EntryPoint = "objc_release")]
    public static partial void Release(nint instance);

    [LibraryImport(Runtime, EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint PoolPush();

    [LibraryImport(Runtime, EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void PoolPop(nint pool);

    /// <summary>
    ///     Everything autoreleased inside <c>using (ObjC.Pool())</c> is released at its end. A .NET program has no
    ///     pool of its own, so without this such objects would pile up for as long as it runs.
    /// </summary>
    public static AutoreleasePool Pool()
    {
        return new AutoreleasePool(PoolPush());
    }

    public readonly ref struct AutoreleasePool
    {
        private readonly nint _pool;

        public AutoreleasePool(nint pool)
        {
            _pool = pool;
        }

        public void Dispose()
        {
            PoolPop(_pool);
        }
    }

    /// <summary>A text of macOS, which is released with the pool.</summary>
    public static nint Text(string text)
    {
        return SendForPointer(GetClass("NSString"), GetSelector("stringWithUTF8String:"), text);
    }

    public static string TextOf(nint text)
    {
        return Marshal.PtrToStringUTF8(SendForPointer(text, GetSelector("UTF8String")));
    }

    /// <summary>
    ///     Creates a <c>CAMetalLayer</c> and makes it what the window's content view shows. The caller owns the
    ///     returned layer.
    /// </summary>
    public static nint AttachMetalLayer(nint window)
    {
        // The class only exists once its framework is loaded.
        NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");

        var layer = SendForPointer(GetClass("CAMetalLayer"), GetSelector("new"));
        var view = SendForPointer(window, GetSelector("contentView"));

        // Setting the layer before asking for one makes this a "layer-hosting" view: AppKit leaves the layer's
        // contents to us.
        Send(view, GetSelector("setLayer:"), layer);
        Send(view, GetSelector("setWantsLayer:"), true);
        Send(layer, GetSelector("setContentsScale:"), SendForDouble(window, GetSelector("backingScaleFactor")));
        return layer;
    }

    /// <summary>
    ///     How long the GPU worked on a finished command buffer, in seconds. SharpMetal declares these two properties
    ///     as pointers, but they are doubles, which come back in another register.
    /// </summary>
    public static double GpuSeconds(nint commandBuffer)
    {
        return SendForDouble(commandBuffer, GetSelector("GPUEndTime")) -
               SendForDouble(commandBuffer, GetSelector("GPUStartTime"));
    }

    /// <summary>
    ///     SharpMetal declares this property as a pointer, but it is a structure of two doubles.
    /// </summary>
    public static void SetDrawableSize(nint layer, int width, int height)
    {
        Send(layer, GetSelector("setDrawableSize:"), new CGSize { Width = width, Height = height });
    }
}
