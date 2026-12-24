//
// GestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Input.Base;

/// <summary>Reads the touchpad on macOS. Elsewhere there is only what a script plays: GLFW reports a wheel, not fingers.</summary>
/// <remarks>
///     AppKit shows every event of this program to a <i>local event monitor</i> before the window gets it. That is the only
///     place that has all of it: pinching, turning, and whether a scroll came from fingers or from a wheel. It runs on the
///     main thread, while the window asks for its events, so nothing here needs a lock. Events are passed on unchanged.
/// </remarks>
public sealed class GestureManager(IInputScript script = null) : IGestureManager, IDisposable
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    // NSEventType.
    private const int Rotate = 18, ScrollWheel = 22, Magnify = 30, SmartMagnify = 32;

    // NSEventPhase.
    private const long Began = 1;

    // NSEventModifierFlagShift.
    private const long Shift = 1 << 17;

    private IntPtr _block;
    private GestureSnapshot _collected;
    private IntPtr _monitor;

    // Kept here, or the garbage collector would take away what AppKit calls.
    private EventHandler _handler;
    private IntPtr _window;

    // A block, Objective-C's lambda, is called with itself as the first argument.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr EventHandler(IntPtr block, IntPtr nsEvent);

    public GestureSnapshot Snapshot
    {
        get;
        private set;
    }

    public void Load(IWindowProvider provider)
    {
        if (!OperatingSystem.IsMacOS() || provider.NativeWindowHandle == IntPtr.Zero || _monitor != IntPtr.Zero)
        {
            return;
        }

        _window = provider.NativeWindowHandle;
        _handler = OnEvent;
        _block = CreateBlock(Marshal.GetFunctionPointerForDelegate(_handler));
        _monitor = Send(GetClass("NSEvent"), Selector("addLocalMonitorForEventsMatchingMask:handler:"),
            (1UL << Rotate) | (1UL << ScrollWheel) | (1UL << Magnify) | (1UL << SmartMagnify), _block);
        Send(_monitor, Selector("retain"));
    }

    public void Update()
    {
        Snapshot = script?.Current is { } played ? played.Gestures : _collected;
        _collected = default;
    }

    public void Dispose()
    {
        if (_monitor == IntPtr.Zero)
        {
            return;
        }

        Send(GetClass("NSEvent"), Selector("removeMonitor:"), _monitor);
        Send(_monitor, Selector("release"));
        Marshal.FreeHGlobal(_block);
        _monitor = _block = IntPtr.Zero;
    }

    private IntPtr OnEvent(IntPtr block, IntPtr nsEvent)
    {
        if (Send(nsEvent, Selector("window")) == _window)
        {
            Collect(nsEvent);
        }

        return nsEvent;
    }

    private void Collect(IntPtr nsEvent)
    {
        switch ((int)Send(nsEvent, Selector("type")))
        {
            case Magnify:
                _collected = _collected with
                {
                    MagnificationDelta = _collected.MagnificationDelta + (float)SendDouble(nsEvent, Selector("magnification")),
                    HasBegun = _collected.HasBegun || HasPhase("phase", Began)
                };
                break;

            case Rotate:
                _collected = _collected with
                {
                    RotationDelta = _collected.RotationDelta + SendFloat(nsEvent, Selector("rotation")) * MathF.PI / 180,
                    HasBegun = _collected.HasBegun || HasPhase("phase", Began)
                };
                break;

            case SmartMagnify:
                _collected = _collected with { IsDoubleTap = true, HasBegun = true };
                break;

            // A wheel has no phases: only fingers are put down, moved and lifted.
            case ScrollWheel when HasPhase("phase", -1) || HasPhase("momentumPhase", -1):
                var slid = Scrolled();
                _collected = _collected with
                {
                    PanDelta = _collected.PanDelta + slid,
                    GlideDelta = _collected.GlideDelta + (HasPhase("momentumPhase", -1) ? slid : Vector2.Zero),
                    IsTouchpadScroll = true,
                    IsScrollInverted = Is("isDirectionInvertedFromDevice"),
                    HasBegun = _collected.HasBegun || HasPhase("phase", Began)
                };
                break;

            // How far a notch scrolls depends on how fast it is turned, so only the direction counts.
            case ScrollWheel:
                var (turned, isInverted) = (Scrolled(), Is("isDirectionInvertedFromDevice"));
                // With Shift held, macOS makes a sideways wheel of it.
                var way = turned.Y == 0 && HasPhase("modifierFlags", Shift) ? turned.X : turned.Y;
                _collected = _collected with
                {
                    WheelNotches = _collected.WheelNotches + (Is("hasPreciseScrollingDeltas") ? 0 : Math.Sign(way) * (isInverted ? -1 : 1)),
                    IsScrollInverted = isInverted
                };
                break;
        }

        Vector2 Scrolled()
        {
            return new Vector2((float)SendDouble(nsEvent, Selector("scrollingDeltaX")), (float)SendDouble(nsEvent, Selector("scrollingDeltaY")));
        }

        // A BOOL is one byte; the rest of the register can be anything.
        bool Is(string name)
        {
            return ((long)Send(nsEvent, Selector(name)) & 0xff) != 0;
        }

        bool HasPhase(string name, long which)
        {
            return ((long)Send(nsEvent, Selector(name)) & which) != 0;
        }
    }

    // What the C compiler makes of a block that captures nothing.
    private static IntPtr CreateBlock(IntPtr function)
    {
        const int isGlobal = 1 << 28;
        var size = Marshal.SizeOf<Block>();
        var block = Marshal.AllocHGlobal(size + Marshal.SizeOf<BlockDescriptor>());
        Marshal.StructureToPtr(new BlockDescriptor { Size = (ulong)size }, block + size, false);
        Marshal.StructureToPtr(new Block
        {
            Class = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.dylib"), "_NSConcreteGlobalBlock"),
            Flags = isGlobal,
            Function = function,
            Descriptor = block + size
        }, block, false);
        return block;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Block
    {
        public IntPtr Class;
        public int Flags;
        public int Reserved;
        public IntPtr Function;
        public IntPtr Descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public ulong Reserved;
        public ulong Size;
    }

    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern IntPtr GetClass(string name);

    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern IntPtr Selector(string name);

    // One native function; its real signature is that of the method it calls.
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, ulong mask, IntPtr block);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern double SendDouble(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern float SendFloat(IntPtr receiver, IntPtr selector);
}
