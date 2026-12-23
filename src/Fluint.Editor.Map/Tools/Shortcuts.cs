//
// Shortcuts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Editor.Map.Tools;

/// <summary>What keys are called on this computer. Both Cmd and Ctrl work everywhere; only the name shown differs.</summary>
public static class Shortcuts
{
    public static string Command => OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";
}
