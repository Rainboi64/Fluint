//
// ThemeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Numerics;
using Fluint.Configuration.Base;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Implementation.Configuration.Tests;

public class ThemeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-theme-").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public void WhatTheFileSaysIsUsed()
    {
        Directory.CreateDirectory(Path.Combine(_root, "UI"));
        File.WriteAllText(Path.Combine(_root, "UI", "ThemeConfiguration.json"), """
            { "FrameRounding": 3.0, "WindowPadding": { "X": 1.0, "Y": 2.0 }, "WindowBg": { "X": 0.5, "Y": 0.25, "Z": 0.75, "W": 1.0 } }
            """);

        var theme = new ConfigurationManager(_root, _ => { }).Get<ThemeConfiguration>();
        Assert.Equal(3, theme.FrameRounding);
        Assert.Equal(new Vector2(1, 2), theme.WindowPadding);
        Assert.Equal(new Vector4(0.5f, 0.25f, 0.75f, 1), theme.WindowBg);
    }
}
