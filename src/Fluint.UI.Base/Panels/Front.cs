//
// Front.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.UI.Base.Panels;

/// <summary>Which window is in front. Not in the public part of ImGui: there it can only be changed together with the keyboard.</summary>
internal static class Front
{
    /// <summary>Puts the window that is being drawn over all others.</summary>
    public static void Bring()
    {
        Internals.BringToFront(Internals.CurrentWindow());
    }
}
