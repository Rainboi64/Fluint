//
// IScriptBoxes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>A class with boxes for scripts: public static methods with <see cref="ScriptBoxAttribute" /> or <see cref="ScriptEventAttribute" />.</summary>
/// <remarks>
///     <para>
///         The parameters are the inputs, and the result is the output; a tuple with names is several. <c>[Value]</c> describes an
///         input and gives it limits. Types are those of <see cref="ScriptTypes" />, enumerations for a choice, and <c>T</c> of a
///         generic method for any type.
///     </para>
///     <para>
///         These parameters are no inputs, the box gets them by itself: <see cref="IScript" />, <see cref="ScriptDice" />, and
///         <see cref="PieceName" /> for what a thing that is made here is called. A <see cref="ScriptCells{T}" /> is the name of
///         a variable that every cell has.
///     </para>
///     <para>Boxes are called by many threads at once and keep nothing. The class has no constructor with parameters.</para>
/// </remarks>
/// <example>
///     <code>
///     [ScriptBox("half-way", "The place in the middle between two others.")]
///     public static Pose HalfWay(Pose from, Pose to) => from with { Position = (from.Position + to.Position) * 0.5f };
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface IScriptBoxes : IModule;

/// <param name="name">What files call it.</param>
/// <param name="description">What it does, in a sentence or two.</param>
/// <param name="line">Leave it out.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ScriptBoxAttribute(string name, string description, [CallerLineNumber] int line = 0) : Attribute
{
    public string Name => name;

    public string Description => description;

    public int Line => line;

    /// <summary>Its name on the screen, in English, when its words alone would not say it: <c>every-cell</c> is "Every cell, each beat".</summary>
    public string? Title
    {
        get;
        set;
    }

    /// <summary>Other words that people look for it with, besides its title and what it says about itself, with spaces between them: "press input keyboard".</summary>
    public string Words
    {
        get;
        set;
    } = "";

    /// <summary>
    ///     Whether it does something, and so has its place in the order of white wires. One that does not only calculates: it is
    ///     asked as often as somebody needs it, and always has the same answer.
    /// </summary>
    public bool Acts
    {
        get;
        set;
    }

    /// <summary>The name of the output, for a result that is no tuple. For a tuple, the one that a wire means which does not say from where it comes.</summary>
    public string Output
    {
        get;
        set;
    } = "result";
}

/// <summary>For what an event runs.</summary>
public enum ScriptEach
{
    Once,

    /// <summary>For every cell of the grid. It has the output <c>cell</c>.</summary>
    Cell,

    /// <summary>For every object of the level. It has the output <c>block</c>.</summary>
    Block
}

/// <summary>What an event waits for. This also says what its method looks like.</summary>
public enum ScriptWhen
{
    /// <summary>A time. The method gets a <see cref="ScriptClock" /> and says at which second it happens next, or null for never again.</summary>
    Time,

    /// <summary>Something that others say. The method gets a <see cref="ScriptSignal" /> of the kind <see cref="ScriptEventAttribute.On" /> and says whether this is one for it.</summary>
    Signal,

    /// <summary>
    ///     Something to look at. The method gets the <see cref="IScript" /> and says whether it is so now. It is asked before every beat, and the event happens when that
    ///     becomes true.
    /// </summary>
    Change,

    /// <summary>The end of a moment in which the script did something. The method says whether it wants to come then. The event sees what is new, and is still in the same moment.</summary>
    After
}

/// <summary>Marks an input for an object or a cell that is none without a wire. All others are the own object then, or the one that the event runs for.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class NoneWithoutWireAttribute : Attribute;

/// <summary>Marks an input that is the name of a key, as in <see cref="Input.KeyNames" />. So it is known which keys a script listens to before it runs.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class KeyNameAttribute : Attribute;

/// <summary>Marks an event: a method that says when it happens, see <see cref="ScriptWhen" />. Its other parameters are inputs.</summary>
/// <param name="name">What files call it.</param>
/// <param name="description">When it happens.</param>
/// <param name="line">Leave it out.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ScriptEventAttribute(string name, string description, [CallerLineNumber] int line = 0) : Attribute
{
    public string Name => name;

    public string Description => description;

    public int Line => line;

    public ScriptWhen When
    {
        get;
        set;
    }

    /// <summary>Its name on the screen, in English, when its words alone would not say it: <c>every-cell</c> is "Every cell, each beat".</summary>
    public string? Title
    {
        get;
        set;
    }

    /// <summary>Other words that people look for it with, besides its title and what it says about itself, with spaces between them: "press input keyboard".</summary>
    public string Words
    {
        get;
        set;
    } = "";

    /// <summary>The kind of signals it waits for, see <see cref="ScriptSignal.Kind" />.</summary>
    public string On
    {
        get;
        set;
    } = "";

    public ScriptEach Each
    {
        get;
        set;
    }

    /// <summary>
    ///     For an event for every cell: the name of its input that names a variable of cells, or empty. When somebody sets that input, the
    ///     event only runs where a cell has something or touches one that does, and what is empty costs next to nothing.
    /// </summary>
    public string Near
    {
        get;
        set;
    } = "";

    /// <summary>For a living thing: what it grows from.</summary>
    public StrokeKind[] Grows
    {
        get;
        set;
    } = [];

    /// <summary>Whether it happens again and again. A living thing would never be fully grown.</summary>
    public bool Repeats
    {
        get;
        set;
    }

    /// <summary>A method of the same class that gets an <see cref="IScript" /> and gives the outputs of the event.</summary>
    public string? Gives
    {
        get;
        set;
    }

    /// <summary>For an event that can go several ways: the names of its white outputs. <see cref="Way" /> says which of them it takes.</summary>
    public string[] Then
    {
        get;
        set;
    } = [""];

    /// <summary>With several in <see cref="Then" />: a method of the same class that gets an <see cref="IScript" /> and says which one it is this time, from 0.</summary>
    public string? Way
    {
        get;
        set;
    }
}

/// <param name="Last">When it happened last, in seconds, or null.</param>
/// <param name="Now">What time it is.</param>
/// <param name="Beat">The time between two beats of the script.</param>
public readonly record struct ScriptClock(double? Last, double Now, double Beat)
{
    /// <summary>For something that happens one time.</summary>
    public double? Once => Last == null ? Now : null;

    /// <summary>For something that happens again and again. The first time is this long after the start.</summary>
    public double? Every(double seconds)
    {
        // One that is added later keeps to the same times as if it had been there from the start.
        return Last + seconds ?? (Math.Floor(Now / seconds + 1e-9) + 1) * seconds;
    }
}

/// <summary>What a box in C# sees of the run it is in.</summary>
public interface IScript
{
    /// <summary>In seconds, since it was started.</summary>
    double Time
    {
        get;
    }

    /// <summary>Between two beats, in seconds.</summary>
    double Beat
    {
        get;
    }

    /// <summary>The object that the script is on, or none when it runs on the level itself.</summary>
    ScriptBlock Self
    {
        get;
    }

    /// <summary>What has made the event happen, for one that waits for signals.</summary>
    ScriptSignal? Signal
    {
        get;
    }

    /// <exception cref="ScriptException">The script has no grid.</exception>
    CellGridInfo Grid
    {
        get;
    }

    /// <summary>Whether the grid belongs to the level. Then one that is one cell high lies under everything, however high that is, as a ground does.</summary>
    bool IsGridOfLevel
    {
        get;
    }

    /// <summary>What a living thing grows from, or null on a level.</summary>
    GrownFrom? GrownFrom
    {
        get;
    }

    /// <summary>Changes objects. For a box that says that it acts.</summary>
    IScriptChanges Change
    {
        get;
    }

    /// <summary>Set when the run is stopped. Only a box that calculates for long has to look.</summary>
    CancellationToken Stopping
    {
        get;
    }

    /// <summary>An object as it was before this moment, or null when it is gone.</summary>
    WorldObject? Find(ScriptBlock block);

    /// <summary>The objects in a part of the level, in a fixed order. One that only touches is not in it.</summary>
    ScriptList<ScriptBlock> BlocksIn(LevelBounds bounds, ScriptBlock except = default);

    bool IsSomethingIn(LevelBounds bounds, ScriptBlock except = default);

    /// <summary>An object by its name, or none. In a copy of a prefab one of that copy comes first.</summary>
    ScriptBlock Find(string name);

    /// <summary>What a joint of the level does now, or null when there is none of that name.</summary>
    ScriptJoint? Joint(string name);

    /// <summary>Whether somebody has taken over what the script is on and holds a key, by its name as in <see cref="Input.KeyNames" />. See <see cref="Machines.ILevelKeys" />.</summary>
    /// <exception cref="ScriptException">There is no such key.</exception>
    bool IsKeyHeld(string key);

    /// <summary>The nearest place on what a living thing grows on, or in one direction. When it grows on nothing, the point itself.</summary>
    /// <returns>Null when there is none in this direction.</returns>
    SurfacePoint? On(Vector3 point, Vector3 along = default);
}

/// <summary>Changes objects. All of it happens at the end of the moment; of two changes that one run makes to the same thing, the later one counts.</summary>
public interface IScriptChanges
{
    /// <param name="block">Which one.</param>
    /// <param name="place">Its middle, and how it is turned.</param>
    /// <param name="needsRoom">Only when nothing is there.</param>
    void Move(ScriptBlock block, Pose place, bool needsRoom = false);

    void Remove(ScriptBlock block);

    void SetMaterial(ScriptBlock block, string material);

    void SetClass(ScriptBlock block, string className);

    void SetProperty(ScriptBlock block, string property, double value);

    /// <summary>A new object of the level, or a piece of a living thing.</summary>
    /// <param name="shape">What to make.</param>
    /// <param name="name">For a piece: its name. See <see cref="IScriptBoxes" />.</param>
    /// <returns>The new object. It is there after this moment, but can already be changed, told something or kept in a variable. None for a piece.</returns>
    ScriptBlock Make(ScriptShape shape, PieceName name);

    /// <summary>Says something to others. It arrives in the next moment.</summary>
    void Tell(ScriptSignal signal);

    /// <summary>Gives the motor of a joint another speed, as long as the level plays.</summary>
    /// <param name="joint">The name of the joint.</param>
    /// <param name="speed">Turns in a minute for a hinge, metres in a second for a slider.</param>
    void SetSpeed(string joint, double speed);

    /// <summary>Lets the motor of a joint go to a place and hold it, as long as the level plays.</summary>
    /// <param name="joint">The name of the joint.</param>
    /// <param name="place">Degrees for a hinge, metres for a slider, counted from where it is at rest.</param>
    void SetPlace(string joint, double place);

    /// <summary>Gives a joint another friction, as a brake does, as long as the level plays.</summary>
    /// <param name="joint">The name of the joint.</param>
    /// <param name="friction">N·m for a hinge, N for a slider. 0 for none.</param>
    void SetFriction(string joint, double friction);

    /// <summary>Lets something fall and collide from now on, or no longer. Only while a level plays.</summary>
    /// <param name="block">An object, a group or a copy.</param>
    /// <param name="isLoose">Whether it is loose. One that no longer is stays where it is then.</param>
    /// <param name="apart">Whether each piece of a group or a copy falls for itself.</param>
    void SetLoose(ScriptBlock block, bool isLoose, bool apart = false);

    /// <summary>Pushes something loose. What is not loose does not notice. Several pushes add up.</summary>
    /// <param name="block">An object, or a group or a copy, and then each piece of it.</param>
    /// <param name="speed">How much faster it gets, whatever it weighs, in metres per second.</param>
    /// <param name="turning">How much faster it turns, as an axis in radians per second.</param>
    void Push(ScriptBlock block, Vector3 speed, Vector3 turning = default);

    /// <summary>Something that is there as long as this box shows it whenever its event happens.</summary>
    void Show(ScriptShape shape);

    /// <summary>Takes something over with the keyboard, as a click does. Whoever plays drives it from the next step on. Only while a level plays.</summary>
    /// <param name="block">An object, a group or a copy. The scripts on it and on its machine hear the keys.</param>
    void TakeOver(ScriptBlock block);

    /// <summary>Gives back what is taken over, whoever took it.</summary>
    void GiveBack();

    /// <summary>Lets the view of whoever plays go along with something, until something else is taken over. Only while a level plays.</summary>
    /// <param name="block">An object, a group or a copy.</param>
    /// <param name="distance">How far behind it, in metres.</param>
    /// <param name="height">How far above its middle, in metres.</param>
    /// <param name="soft">How many seconds it takes to come behind it when it turns.</param>
    void Follow(ScriptBlock block, double distance, double height, double soft);
}

/// <param name="Value">How far it has turned, in degrees, or moved, in metres.</param>
/// <param name="Speed">Of its motor: turns in a minute, or metres in a second. Null without a motor.</param>
public readonly record struct ScriptJoint(double Value, double? Speed);

/// <param name="Place">The middle of it, and how it is turned.</param>
/// <param name="Size">In metres.</param>
/// <param name="Material">The material, or empty.</param>
/// <param name="Class">On a level, a class such as <c>light</c>, or empty.</param>
/// <param name="Prefab">A prefab to put there instead of a box, or empty. On a level its origin comes to <paramref name="Place" />.</param>
/// <param name="NeedsRoom">On a level, only when nothing is there.</param>
public readonly record struct ScriptShape(Pose Place, Vector3 Size, string Material = "", string Class = "", string Prefab = "", bool NeedsRoom = false);

/// <summary>A box as whoever draws a script sees it.</summary>
/// <param name="Name">What files call it.</param>
/// <param name="About">What it does.</param>
/// <param name="Inputs">In the order of the pins.</param>
/// <param name="Outputs">In the order of the pins.</param>
/// <param name="Then">The names of the white outputs. The one that needs no name is empty.</param>
/// <param name="OnlyCalculates">Whether it has no white wire.</param>
/// <param name="NeedsDotNet">Whether it is made in C#. Otherwise it is an operation of the language, which other compilers know too.</param>
public sealed record ScriptBoxInfo(string Name, string About, IReadOnlyList<ScriptInput> Inputs, IReadOnlyList<ScriptPin> Outputs, IReadOnlyList<string> Then, bool OnlyCalculates, bool NeedsDotNet)
{
    public bool IsEvent
    {
        get;
        init;
    }

    /// <summary>Its name on the screen, in English, or null when its words say it.</summary>
    public string? Title
    {
        get;
        init;
    }

    /// <summary>See <see cref="ScriptBoxAttribute.Words" />.</summary>
    public string Words
    {
        get;
        init;
    } = "";

    /// <summary>The module it comes from, or null.</summary>
    public string? Module
    {
        get;
        init;
    }
}

/// <param name="Name">Its name.</param>
/// <param name="Type">
///     A type of <see cref="ScriptTypes" />, <see cref="Any" />, or <see cref="ListOfAny" />. All that say any have the same one in one box.
/// </param>
/// <param name="About">What it is for.</param>
public sealed record ScriptInput(string Name, string Type, string About)
{
    public const string Any = "any";

    public const string ListOfAny = "list of any";

    /// <summary>The input is the name of a variable that every cell has.</summary>
    public const string CellVariable = "variable of cells";

    /// <summary>As JSON. Null when it has to be set, or when it is the cell or block of the event.</summary>
    public string? Default
    {
        get;
        init;
    }

    /// <summary>Whether the box does not work without it.</summary>
    public bool IsNeeded
    {
        get;
        init;
    }

    /// <summary>For a cell or a block: whether it is none without a wire, and not the own one. See <see cref="NoneWithoutWireAttribute" />.</summary>
    public bool IsNoneWithoutWire
    {
        get;
        init;
    }

    /// <summary>For a cell or a block: whether it can be none when the event does not run for one.</summary>
    public bool CanBeNone
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }

    /// <summary>What a number is measured in, such as "m", or null.</summary>
    public string? Unit
    {
        get;
        init;
    }

    /// <summary>How much one step of a drag changes a number, or null for what suits it.</summary>
    public double? Step
    {
        get;
        init;
    }

    /// <summary>What can be chosen. Such an input is typed and takes no wire.</summary>
    public IReadOnlyList<string>? Choices
    {
        get;
        init;
    }

    /// <summary>Whether it is the name of a key, see <see cref="KeyNameAttribute" />.</summary>
    public bool IsKey
    {
        get;
        init;
    }

    /// <summary>Whether it is only worked out when it is needed, as the two sides of a choice.</summary>
    public bool IsLazy
    {
        get;
        init;
    }
}
