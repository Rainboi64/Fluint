//
// Clipboard.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluint.Layer.Input;
using Fluint.Layer.Windowing;
using ImGuiNET;

namespace Fluint.Browser;

/// <summary>Lets the text fields of ImGui copy and paste through the browser. On a computer ImGui does it by itself, in a page it cannot.</summary>
internal static unsafe class Clipboard
{
    private static IWindow? _window;

    // ImGui reads it after the call, so it stays until the next one.
    private static IntPtr _given;

    /// <summary>Call it when ImGui is there.</summary>
    public static void Connect(IWindow window)
    {
        _window = window;
        ImGui.GetIO().ConfigMacOSXBehaviors = CommandKey.IsMac;
        var platform = ImGui.GetPlatformIO();
        platform.Platform_SetClipboardTextFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*, void>)&Set;
        platform.Platform_GetClipboardTextFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*>)&Get;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Set(IntPtr context, byte* text)
    {
        _window!.Clipboard = Marshal.PtrToStringUTF8((IntPtr)text) ?? "";
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte* Get(IntPtr context)
    {
        Marshal.FreeCoTaskMem(_given);
        return (byte*)(_given = Marshal.StringToCoTaskMemUTF8(_window!.Clipboard));
    }
}
