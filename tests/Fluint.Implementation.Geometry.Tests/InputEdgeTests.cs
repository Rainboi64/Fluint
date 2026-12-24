using System.Linq;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class ButtonStateTests
{
    [Theory]
    //          now    before  held   pressed released
    [InlineData(false, false, false, false, false)] // resting
    [InlineData(true,  false, true,  true,  false)] // went down this frame
    [InlineData(true,  true,  true,  false, false)] // still down
    [InlineData(false, true,  false, false, true)]  // came up this frame
    public void LevelAndEdges_FollowFromTwoSamples(bool isDown, bool wasDown, bool held, bool pressed, bool released)
    {
        var state = new ButtonState(isDown, wasDown);

        Assert.Equal(held, state.Held);
        Assert.Equal(pressed, state.JustPressed);
        Assert.Equal(released, state.JustReleased);
    }
}

public class InputEdgeTimelineTests
{
    // One character per frame: '#' the button is down, '.' it is up.
    private static (string held, string pressed, string released) PlayKey(string timeline)
    {
        var input = new ScriptedInput();
        var held = "";
        var pressed = "";
        var released = "";

        foreach (var frame in timeline)
        {
            if (frame == '#') input.Press(Key.A);
            else input.Release(Key.A);

            held += input.IsKeyHeld(Key.A) ? '#' : '.';
            pressed += input.IsKeyJustPressed(Key.A) ? '#' : '.';
            released += input.IsKeyJustReleased(Key.A) ? '#' : '.';

            input.NextFrame();
        }

        return (held, pressed, released);
    }

    [Fact]
    public void KeyHeldForManyFrames_IsPressedOnce_AndReleasedOnce()
    {
        var (held, pressed, released) = PlayKey("..#####..");

        Assert.Equal("..#####..", held);     // level: every frame it is down
        Assert.Equal("..#......", pressed);  // edge: only the frame it went down
        Assert.Equal(".......#.", released); // edge: only the frame it came up
    }

    [Fact]
    public void TwoTaps_GiveTwoPressesAndTwoReleases()
    {
        var (_, pressed, released) = PlayKey(".#.#.");

        Assert.Equal(".#.#.", pressed);
        Assert.Equal("..#.#", released);
    }

    [Fact]
    public void KeyDownOnTheFirstFrame_CountsAsPressed()
    {
        var (_, pressed, _) = PlayKey("##.");

        Assert.Equal("#..", pressed);
    }

    [Fact]
    public void MouseButtons_UseTheSameRules()
    {
        var input = new ScriptedInput();
        var pressed = "";
        var released = "";

        foreach (var frame in ".###.")
        {
            if (frame == '#') input.Press(MouseButton.Left);
            else input.Release(MouseButton.Left);

            pressed += input.IsMouseButtonJustPressed(MouseButton.Left) ? '#' : '.';
            released += input.IsMouseButtonJustReleased(MouseButton.Left) ? '#' : '.';
            input.NextFrame();
        }

        Assert.Equal(".#...", pressed);
        Assert.Equal("....#", released);
    }

    [Fact]
    public void OtherKeys_AreNotAffected()
    {
        var input = new ScriptedInput();
        input.Press(Key.A);

        Assert.False(input.IsKeyHeld(Key.B));
        Assert.False(input.IsKeyJustPressed(Key.B));
        Assert.Equal(1, new[] { Key.A, Key.B, Key.C }.Count(input.IsKeyJustPressed));
    }
}

public class ChordTests
{
    private static readonly Key[] CtrlPlus = [Key.KeyPadAdd, Key.LeftControl];
    private static readonly Key[] CtrlZ = [Key.Z, Key.LeftControl];
    private static readonly Key[] CtrlShiftZ = [Key.Z, Key.LeftControl, Key.LeftShift];

    // Counts on how many frames the chord fired while `script` plays; each step is one frame.
    private static int CountFires(Key[] chord, params System.Action<ScriptedInput>[] script)
    {
        var input = new ScriptedInput();
        var fires = 0;

        foreach (var step in script)
        {
            step(input);
            if (Chord.IsJustPressed(input, chord)) fires++;
            input.NextFrame();
        }

        return fires;
    }

    [Fact]
    public void ModifierFirst_ThenTrigger_FiresOnce()
    {
        var fires = CountFires(CtrlPlus,
            i => i.Press(Key.LeftControl),
            i => { },                         // Ctrl rests for a frame
            i => i.Press(Key.KeyPadAdd),      // fires here
            i => { },                         // both still held: no repeat
            i => { },
            i => i.Release(Key.KeyPadAdd, Key.LeftControl));

        Assert.Equal(1, fires);
    }

    [Fact]
    public void ModifierAndTriggerOnTheSameFrame_FiresOnce()
    {
        var fires = CountFires(CtrlPlus,
            i => i.Press(Key.LeftControl, Key.KeyPadAdd),
            i => { },
            i => i.Release(Key.KeyPadAdd, Key.LeftControl));

        Assert.Equal(1, fires);
    }

    [Fact]
    public void TriggerFirst_ThenModifier_DoesNotFire()
    {
        // The trigger's edge happened while Ctrl was up, so that press was a plain "+". Adding Ctrl later
        // does not turn it into Ctrl+Plus after the fact.
        var fires = CountFires(CtrlPlus,
            i => i.Press(Key.KeyPadAdd),
            i => i.Press(Key.LeftControl),
            i => { },
            i => i.Release(Key.KeyPadAdd, Key.LeftControl));

        Assert.Equal(0, fires);
    }

    [Fact]
    public void OrderOfKeysInTheBinding_DoesNotMatter()
    {
        Key[] reversed = [Key.LeftControl, Key.KeyPadAdd];

        var fires = CountFires(reversed,
            i => i.Press(Key.LeftControl),
            i => i.Press(Key.KeyPadAdd),
            i => i.Release(Key.KeyPadAdd, Key.LeftControl));

        Assert.Equal(1, fires);
    }

    [Fact]
    public void TriggerTappedTwiceUnderOneModifierHold_FiresTwice()
    {
        var fires = CountFires(CtrlZ,
            i => i.Press(Key.LeftControl),
            i => i.Press(Key.Z),
            i => i.Release(Key.Z),
            i => i.Press(Key.Z),
            i => i.Release(Key.Z, Key.LeftControl));

        Assert.Equal(2, fires);
    }

    [Fact]
    public void ReleasingTheModifierWhileTheTriggerIsHeld_DoesNotFire()
    {
        // The old undo check: "Ctrl came up while Z is down".
        var fires = CountFires(CtrlZ,
            i => i.Press(Key.Z),
            i => i.Press(Key.LeftControl),
            i => i.Release(Key.LeftControl),
            i => i.Release(Key.Z));

        Assert.Equal(0, fires);
    }

    [Fact]
    public void ExtraModifier_BlocksTheShorterChord()
    {
        System.Action<ScriptedInput>[] script =
        [
            i => i.Press(Key.LeftControl, Key.LeftShift),
            i => i.Press(Key.Z),
            i => i.Release(Key.Z, Key.LeftControl, Key.LeftShift)
        ];

        Assert.Equal(0, CountFires(CtrlZ, script));      // Ctrl+Shift+Z is not undo...
        Assert.Equal(1, CountFires(CtrlShiftZ, script)); // ...it is redo
    }

    [Fact]
    public void PlainKey_DoesNotFireWhileAModifierIsHeld()
    {
        Key[] plainS = [Key.S];

        var fires = CountFires(plainS,
            i => i.Press(Key.LeftControl),
            i => i.Press(Key.S),
            i => i.Release(Key.S, Key.LeftControl));

        Assert.Equal(0, fires);
    }

    [Theory]
    [InlineData(Key.S, Key.B)]
    [InlineData(Key.B, Key.S)]
    public void ChordWithoutModifiers_FiresWhenItsLastKeyGoesDown_InEitherOrder(Key first, Key second)
    {
        Key[] chord = [Key.S, Key.B];

        var fires = CountFires(chord,
            i => i.Press(first),
            i => i.Press(second),
            i => { },
            i => i.Release(first, second));

        Assert.Equal(1, fires);
    }

    [Fact]
    public void IsHeld_IsALevel_TrueWhileEveryKeyIsDown()
    {
        var input = new ScriptedInput();

        input.Press(Key.LeftControl);
        Assert.False(Chord.IsHeld(input, CtrlPlus));

        input.Press(Key.KeyPadAdd);
        Assert.True(Chord.IsHeld(input, CtrlPlus));

        input.NextFrame();
        Assert.True(Chord.IsHeld(input, CtrlPlus));

        input.Release(Key.LeftControl);
        Assert.False(Chord.IsHeld(input, CtrlPlus));
    }

    [Fact]
    public void EmptyOrMissingChord_IsNeverHeldOrPressed()
    {
        var input = new ScriptedInput();
        input.Press(Key.A);

        Assert.False(Chord.IsHeld(input, null));
        Assert.False(Chord.IsHeld(input, []));
        Assert.False(Chord.IsJustPressed(input, null));
        Assert.False(Chord.IsJustPressed(input, []));
    }
}

public class BindingsManagerTests
{
    private static (Fluint.Input.Base.BindingsManager bindings, ScriptedInput input) Make()
    {
        var input = new ScriptedInput();
        var bindings = TestModules.CreateBindings();
        bindings.InputManager = input;
        bindings.LoadBindings(
        [
            new Binding { Tag = "GRID_SIZE_INCREASE", MainCombination = [Key.KeyPadAdd, Key.LeftControl] },
            new Binding { Tag = "MOVE_CAMERA", MainCombination = [Key.Space] }
        ]);
        return (bindings, input);
    }

    [Fact]
    public void GridSizeIncrease_FiresWithControlPressedFirst()
    {
        var (bindings, input) = Make();

        input.Press(Key.LeftControl);
        Assert.False(bindings.IsJustPressed("GRID_SIZE_INCREASE"));
        input.NextFrame();

        input.Press(Key.KeyPadAdd);
        Assert.True(bindings.IsJustPressed("GRID_SIZE_INCREASE"));
        input.NextFrame();

        Assert.False(bindings.IsJustPressed("GRID_SIZE_INCREASE")); // held, not pressed again
        Assert.True(bindings.IsHeld("GRID_SIZE_INCREASE"));
    }

    [Fact]
    public void GridSizeIncrease_DoesNotFireWithControlPressedLast()
    {
        var (bindings, input) = Make();

        input.Press(Key.KeyPadAdd);
        Assert.False(bindings.IsJustPressed("GRID_SIZE_INCREASE"));
        input.NextFrame();

        input.Press(Key.LeftControl);
        Assert.False(bindings.IsJustPressed("GRID_SIZE_INCREASE"));
        Assert.True(bindings.IsHeld("GRID_SIZE_INCREASE"));
    }

    [Fact]
    public void MoveCamera_IsHeldForAsLongAsSpaceIsDown()
    {
        var (bindings, input) = Make();

        Assert.False(bindings.IsHeld("MOVE_CAMERA"));

        input.Press(Key.Space);
        Assert.True(bindings.IsHeld("MOVE_CAMERA"));
        input.NextFrame();
        Assert.True(bindings.IsHeld("MOVE_CAMERA"));

        input.Release(Key.Space);
        Assert.False(bindings.IsHeld("MOVE_CAMERA"));
    }

    [Fact]
    public void SecondaryCombination_AlsoTriggersTheBinding()
    {
        var (bindings, input) = Make();
        bindings.LoadBinding(new Binding
        {
            Tag = "TEST", MainCombination = [Key.F1], SecondaryCombination = [Key.F2]
        });

        input.Press(Key.F2);

        Assert.True(bindings.IsJustPressed("TEST"));
    }

    [Fact]
    public void UnknownBinding_IsNeverHeldOrPressed()
    {
        var (bindings, input) = Make();
        input.Press(Key.A);

        Assert.False(bindings.IsHeld("NO_SUCH_BINDING"));
        Assert.False(bindings.IsJustPressed("NO_SUCH_BINDING"));
    }
}
