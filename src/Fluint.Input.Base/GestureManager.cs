//
// GestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Input.Base;

public class GestureManager : IGestureManager
{
    // ── ObjC runtime ─────────────────────────────────────────────────────────

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr Sel(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_allocateClassPair")]
    private static extern IntPtr ObjcAllocateClassPair(IntPtr superclass, string name, int extra);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_registerClassPair")]
    private static extern void ObjcRegisterClassPair(IntPtr cls);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "class_addMethod")]
    private static extern bool ClassAddMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);

    // objc_msgSend variants — same native entry point, different C# signatures
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s, IntPtr a1);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s, IntPtr a1, IntPtr a2);

    // double-returning send (ARM64: same entry point handles all returns)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern double SendD(IntPtr r, IntPtr s);

    // void send with double arg (setMagnification:/setRotation:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVD(IntPtr r, IntPtr s, double v);

    // NSInteger arg (setNumberOfTouchesRequired:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVPtr(IntPtr r, IntPtr s, IntPtr nsi);

    // CGPoint-returning send (translationInView:) — ARM64 returns struct in v0/v1
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CGPoint SendCGPoint(IntPtr r, IntPtr s, IntPtr view);

    // void send with CGPoint + IntPtr (setTranslation:inView:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVCGPointPtr(IntPtr r, IntPtr s, CGPoint p, IntPtr view);

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint
    {
        public double X;
        public double Y;
    }

    // ── Callback delegate type ────────────────────────────────────────────────
    // ObjC method signature: (id self, SEL _cmd, id recognizer)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GestureCallback(IntPtr self, IntPtr sel, IntPtr recognizer);

    // ── Accumulators (written from AppKit thread, drained on main thread) ────
    private float _magnification;
    private float _rotation;
    private float _panX;
    private float _panY;
    private bool _enabled;

    // Hold delegates in fields to prevent GC collection
    private GestureCallback _magnifyDelegate;
    private GestureCallback _rotateDelegate;
    private GestureCallback _panDelegate;

    public GestureSnapshot Snapshot { get; private set; }

    // ── IGestureManager ───────────────────────────────────────────────────────

    public void Load(IWindowProvider provider)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return;

        var nsWindow = provider.NativeWindowHandle;
        if (nsWindow == IntPtr.Zero) return;

        var nsView = Send(nsWindow, Sel("contentView"));
        if (nsView == IntPtr.Zero) return;

        // AllocateClassPair returns IntPtr.Zero if name already registered (safe on hot reload)
        var nsObjectClass = ObjcGetClass("NSObject");
        var delegateClass = ObjcAllocateClassPair(nsObjectClass, "FluintGestureDelegate", 0);
        if (delegateClass == IntPtr.Zero) return;

        // Root the delegates in fields before passing pointers to the ObjC runtime
        _magnifyDelegate = OnMagnify;
        _rotateDelegate = OnRotate;
        _panDelegate = OnPan;

        // type encoding "v@:@" = void return, id self, SEL _cmd, id arg
        ClassAddMethod(delegateClass, Sel("handleMagnify:"),
            Marshal.GetFunctionPointerForDelegate(_magnifyDelegate), "v@:@");
        ClassAddMethod(delegateClass, Sel("handleRotate:"),
            Marshal.GetFunctionPointerForDelegate(_rotateDelegate), "v@:@");
        ClassAddMethod(delegateClass, Sel("handlePan:"),
            Marshal.GetFunctionPointerForDelegate(_panDelegate), "v@:@");

        ObjcRegisterClassPair(delegateClass);

        var delegateInstance = Send(Send(delegateClass, Sel("alloc")), Sel("init"));

        AttachRecognizer(nsView, delegateInstance, "NSMagnificationGestureRecognizer", "handleMagnify:");
        AttachRecognizer(nsView, delegateInstance, "NSRotationGestureRecognizer", "handleRotate:");
        AttachPanRecognizer(nsView, delegateInstance);

        _enabled = true;
    }

    public void Update()
    {
        if (!_enabled)
        {
            Snapshot = default;
            return;
        }

        Snapshot = new GestureSnapshot
        {
            MagnificationDelta = Interlocked.Exchange(ref _magnification, 0f),
            RotationDelta = Interlocked.Exchange(ref _rotation, 0f),
            PanDelta = new Vector2(
                Interlocked.Exchange(ref _panX, 0f),
                Interlocked.Exchange(ref _panY, 0f))
        };
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private static void AttachRecognizer(IntPtr view, IntPtr target, string className, string action)
    {
        var cls = ObjcGetClass(className);
        var recognizer = Send(
            Send(cls, Sel("alloc")),
            Sel("initWithTarget:action:"),
            target,
            Sel(action));
        // Prevent recognizer from delaying or consuming normal mouse button events
        SendVPtr(recognizer, Sel("setDelaysPrimaryMouseButtonEvents:"), IntPtr.Zero);
        SendVPtr(recognizer, Sel("setDelaysSecondaryMouseButtonEvents:"), IntPtr.Zero);
        SendVPtr(recognizer, Sel("setDelaysOtherMouseButtonEvents:"), IntPtr.Zero);
        Send(view, Sel("addGestureRecognizer:"), recognizer);
    }

    private static void AttachPanRecognizer(IntPtr view, IntPtr target)
    {
        var cls = ObjcGetClass("NSPanGestureRecognizer");
        var recognizer = Send(
            Send(cls, Sel("alloc")),
            Sel("initWithTarget:action:"),
            target,
            Sel("handlePan:"));
        SendVPtr(recognizer, Sel("setNumberOfTouchesRequired:"), (IntPtr)2);
        // Prevent recognizer from delaying or consuming normal mouse button events
        SendVPtr(recognizer, Sel("setDelaysPrimaryMouseButtonEvents:"), IntPtr.Zero);
        SendVPtr(recognizer, Sel("setDelaysSecondaryMouseButtonEvents:"), IntPtr.Zero);
        SendVPtr(recognizer, Sel("setDelaysOtherMouseButtonEvents:"), IntPtr.Zero);
        Send(view, Sel("addGestureRecognizer:"), recognizer);
    }

    // ── Gesture callbacks (called from AppKit thread) ─────────────────────────

    private void OnMagnify(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var delta = (float)SendD(recognizer, Sel("magnification"));
        // Reset so each callback gives an incremental delta, not cumulative
        SendVD(recognizer, Sel("setMagnification:"), 0.0);
        AddToAccumulator(ref _magnification, delta);
    }

    private void OnRotate(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var delta = (float)SendD(recognizer, Sel("rotation"));
        SendVD(recognizer, Sel("setRotation:"), 0.0);
        AddToAccumulator(ref _rotation, delta);
    }

    private void OnPan(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var translation = SendCGPoint(recognizer, Sel("translationInView:"), IntPtr.Zero);
        // Reset so next callback gives incremental delta
        SendVCGPointPtr(recognizer, Sel("setTranslation:inView:"),
            new CGPoint { X = 0, Y = 0 }, IntPtr.Zero);
        AddToAccumulator(ref _panX, (float)translation.X);
        AddToAccumulator(ref _panY, (float)translation.Y);
    }

    // Thread-safe float add via CAS loop
    private static void AddToAccumulator(ref float field, float delta)
    {
        float current, updated;
        do
        {
            current = field;
            updated = current + delta;
        } while (Interlocked.CompareExchange(ref field, updated, current) != current);
    }
}
