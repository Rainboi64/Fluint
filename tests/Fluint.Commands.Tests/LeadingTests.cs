//
// LeadingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Graphics.API.Common.Input;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Commands.Tests;

/// <summary>Somebody leads the mouse and the keyboard, and the person takes them back.</summary>
public sealed class LeadingTests
{
    private static readonly InputScriptFrame B = new(new Vector2(3, 4), new HashSet<Key> { Key.B }, new HashSet<MouseButton>(), default, "b");

    private readonly InputScript _script = new();

    [Fact]
    public void ItWorksWithoutScriptsForTests_CountsAsAnAgent_AndEndsByItself()
    {
        var left = 2;
        _script.Lead(() => left-- > 0 ? B : null!, () => Assert.Fail("Nobody took it."));
        _script.NextFrame();
        Assert.Same(B, _script.Current);
        Assert.Empty(_script.Previous.Keys); // So the key counts as pressed just now.
        Assert.True(_script.IsAgentPlaying);
        _script.NextFrame();
        Assert.Same(B, _script.Previous);
        _script.NextFrame();
        Assert.Null(_script.Current);
        Assert.True(_script.IsAgentPlaying); // The UI hears of the last click a little later.
        for (var i = 0; i < 40; i++)
        {
            _script.NextFrame();
        }

        Assert.False(_script.IsAgentPlaying);
    }

    [Fact]
    public void ThePersonTakesItAtOnce_AndWhatTheyPressedDoesNothing()
    {
        var taken = 0;
        _script.Lead(() => B, () => taken++);
        _script.NextFrame();
        Assert.False(_script.TryRelease());
        Assert.Equal(1, taken);
        Assert.Empty(_script.Current.Keys);
        _script.NextFrame();
        Assert.Empty(_script.Current.Keys);
        Assert.False(_script.TryRelease());
        for (var i = 0; i < 20; i++)
        {
            _script.NextFrame();
        }

        Assert.Null(_script.Current);
        Assert.True(_script.TryRelease());
        Assert.Equal(1, taken);
    }

    [Fact]
    public void WhoeverIsReplacedCannotStopTheNext()
    {
        var first = _script.Lead(() => B, null!);
        var second = _script.Lead(() => B, null!);
        first.Dispose();
        _script.NextFrame();
        Assert.Same(B, _script.Current);
        second.Dispose();
        _script.NextFrame();
        _script.NextFrame();
        Assert.Null(_script.Current);
    }
}
