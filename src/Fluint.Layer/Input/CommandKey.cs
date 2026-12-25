//
// CommandKey.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Input;

/// <summary>The key that most shortcuts begin with, in the words of the computer that the person sits at.</summary>
public static class CommandKey
{
    /// <summary>
    ///     Whether it is a Mac, with a key Cmd and usually a touchpad. The host says so when the program itself cannot know, as in a page:
    ///     there the browser is the system.
    /// </summary>
    public static bool IsMac
    {
        get;
        set;
    } = OperatingSystem.IsMacOS();

    /// <summary>What is written on it.</summary>
    public static string Name => IsMac ? "Cmd" : "Ctrl";
}
