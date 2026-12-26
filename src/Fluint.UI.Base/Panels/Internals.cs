//
// Internals.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Runtime.InteropServices;
using System.Text;

namespace Fluint.UI.Base.Panels;

/// <summary>What Dear ImGui keeps for itself and ImGui.NET therefore does not have: windows in front, and how its own tabs move them.</summary>
/// <remarks>They are declared and not looked up by name, because in a page there is no library to look into: the build has to see what is called.</remarks>
internal static unsafe partial class Internals
{
    private const string Library = "cimgui";

    /// <summary>The number that ImGui makes of a name.</summary>
    public static uint Hash(string text, uint seed)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* first = bytes)
        {
            return HashStr(first, (nuint)bytes.Length, seed);
        }
    }

    [LibraryImport(Library, EntryPoint = "igGetCurrentWindow")]
    public static partial nint CurrentWindow();

    [LibraryImport(Library, EntryPoint = "igGetCurrentWindowRead")]
    public static partial nint CurrentWindowRead();

    [LibraryImport(Library, EntryPoint = "igGetWindowDockNode")]
    public static partial nint DockNode();

    [LibraryImport(Library, EntryPoint = "igBringWindowToDisplayFront")]
    public static partial void BringToFront(nint window);

    [LibraryImport(Library, EntryPoint = "igStartMouseMovingWindowOrNode")]
    public static partial void StartMoving(nint window, nint node, [MarshalAs(UnmanagedType.U1)] bool undocks);

    [LibraryImport(Library, EntryPoint = "igImHashStr")]
    private static partial uint HashStr(byte* text, nuint length, uint seed);
}
