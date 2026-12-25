//
// Front.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.InteropServices;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>Which window is in front. Not in the public part of ImGui: there it can only be changed together with the keyboard.</summary>
internal static class Front
{
    private static readonly WindowFunction CurrentWindow = Find<WindowFunction>("igGetCurrentWindow");
    private static readonly FrontFunction BringToFront = Find<FrontFunction>("igBringWindowToDisplayFront");

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr WindowFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FrontFunction(IntPtr window);

    /// <summary>Puts the window that is being drawn over all others.</summary>
    public static void Bring()
    {
        BringToFront(CurrentWindow());
    }

    private static T Find<T>(string name) where T : Delegate
    {
        return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(NativeLibrary.Load("cimgui", typeof(ImGui).Assembly, null), name));
    }
}
