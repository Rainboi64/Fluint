//
// KeyNamesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>What is written on the keys that are shown, and which of them mean the same.</summary>
public sealed class KeyNamesTests : IDisposable
{
    public void Dispose()
    {
        KeyNames.Learn(_ => null);
    }

    [Fact]
    public void AKeyIsCalledWhatIsPrintedOnIt_AndACommandStillKnowsItByItsPlace()
    {
        KeyNames.Learn(key => key switch { Key.Q => "a", Key.A => "q", Key.W => "z", Key.Z => "w", Key.M => ",", Key.Semicolon => "m", Key.D1 => "&", _ => null });
        Assert.Equal(["A", "Q", "Z", "W", ",", "M"], new[] { Key.Q, Key.A, Key.W, Key.Z, Key.M, Key.Semicolon }.Select(KeyNames.OnKeyboard));
        Assert.Equal("1", KeyNames.OnKeyboard(Key.D1)); // It writes & there, but everybody calls it 1.
        Assert.Equal(("Q", "E"), (KeyNames.Of(Key.Q), KeyNames.OnKeyboard(Key.E)));
        Assert.True(KeyNames.TryParse("Q", out var place));
        Assert.Equal(Key.Q, place);
        Assert.Equal($"{CommandKey.Name}+W", KeyStroke.Of(Key.LeftControl, Key.Z).Name);
        Assert.Equal([Key.LeftControl, Key.Z], KeyStroke.Of(Key.LeftControl, Key.Z).Keys);
    }

    [Fact]
    public void AGermanKeyboardHasItsOwnLetters_AndOneThatIsNotLatinShowsTheLatinOnes()
    {
        KeyNames.Learn(key => key switch { Key.Y => "z", Key.Z => "y", Key.LeftBracket => "ü", Key.Slash => "-", _ => null });
        Assert.Equal(["Z", "Y", "Ü", "-"], new[] { Key.Y, Key.Z, Key.LeftBracket, Key.Slash }.Select(KeyNames.OnKeyboard));
        KeyNames.Learn(key => key switch { Key.Q => "ض", Key.Z => "ئ", Key.A => "", Key.S => " ", _ => null });
        Assert.Equal(["Q", "Z", "A", "S"], new[] { Key.Q, Key.Z, Key.A, Key.S }.Select(KeyNames.OnKeyboard));
    }

    [Fact]
    public void WhatIsHeldComesFirst_LeftAndRightAreTheSame_AndShiftAloneIsAKeyToo()
    {
        Assert.Equal((KeyModifiers.Command | KeyModifiers.Shift, Key.Z), KeyMapContent.PlaceOf(KeyStroke.Of(Key.RightShift, Key.LeftSuper, Key.Z)));
        Assert.Equal((KeyModifiers.None, Key.LeftShift), KeyMapContent.PlaceOf(KeyStroke.Of(Key.RightShift)));
        Assert.Equal("Shift", KeyStroke.Of(Key.LeftShift).Name);
    }

    [Fact]
    public void WhatCannotBeDoneIsOnNoKey_AndAKeyWithTwoMeaningsIsFound()
    {
        var content = new KeyMapContent([Of("a", Key.A), Of("b", Key.A), Of("c", Key.C) with { Problem = "Not now" }, Of("d", Key.D) with { Condition = "with the right button" }, Of("e", Key.E, Key.F)]);
        Assert.Equal("a", content.At(KeyModifiers.None, Key.A)?.Id);
        Assert.Null(content.At(KeyModifiers.None, Key.C));
        Assert.Null(content.At(KeyModifiers.None, Key.D));
        Assert.Null(content.At(KeyModifiers.Shift, Key.A));
        Assert.Equal("e", content.At(KeyModifiers.None, Key.F)?.Id);
        Assert.Equal(["a", "b"], Assert.Single(content.Clashes).Does.Select(action => action.Id));

        static PanelAction Of(string id, params Key[] keys)
        {
            return new PanelAction(id, id, null) { Keys = [.. keys.Select(key => KeyStroke.Of(key))] };
        }
    }

    [Theory]
    [InlineData(Key.X, false, false, NodeOrder.Delete)]
    [InlineData(Key.X, true, false, NodeOrder.Cut)]
    [InlineData(Key.Z, true, false, NodeOrder.Undo)]
    [InlineData(Key.Z, true, true, NodeOrder.Redo)]
    [InlineData(Key.Y, true, true, NodeOrder.Redo)]
    [InlineData(Key.C, false, true, NodeOrder.Frame)]
    [InlineData(Key.Tab, true, true, NodeOrder.Leave)]
    [InlineData(Key.Backspace, true, false, NodeOrder.Delete)]
    [InlineData(Key.Z, false, false, null)]
    [InlineData(Key.D, false, true, null)]
    public void AKeyInADrawingOfBoxesOrdersWhatTheTableSays(Key key, bool isCommand, bool isShift, NodeOrder? order)
    {
        Assert.Equal(order, NodeKeys.OrderOf(key, isCommand, isShift));
    }
}
