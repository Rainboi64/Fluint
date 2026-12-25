//
// Blocks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes that make, find and change objects.</summary>
public sealed class Blocks : IScriptBoxes
{
    private const string OfClass = "Only those of this class, such as \"person\". Empty for all.";
    private const string Others = "Leaves out the object that the script is on, and what is in the same copy of a prefab.";
    private const string Room = "Only when nothing is there. A living thing always gets its piece.";

    [ScriptBox("make-block", "Makes a block that stands on a place: a block of the level, or a piece of a living thing. Boxes after it can already move the block, change it or tell it something.", Acts = true, Output = "top")]
    public static (Pose Top, ScriptBlock Block) Make(IScript script, PieceName name, [Value("The middle of its underside, and how it is turned.")] Pose at, [Value("How long it is, in metres.", Min = 0.001, Unit = "m")] double @long = 1,
        [Value("How thick it is, in metres.", Min = 0.001, Unit = "m")] double thick = 0.2, [Value("How deep it is, in metres. 0 is as deep as it is thick.", Min = 0, Unit = "m")] double deep = 0,
        [Value("What it is made of.")] string material = "", [Value("In a living thing: a prefab to put there instead.")] string prefab = "", [Value("On a level: a class such as \"light\".")] string @class = "",
        [Value(Room)] bool needsRoom = false, [Value("In a living thing: one more step in its name.")] string called = "")
    {
        var size = new Vector3((float)thick, (float)@long, (float)(deep > 0 ? deep : thick));
        var middle = at.ToWorld(Pose.At(new Vector3(0, size.Y / 2, 0)));
        var isPiece = script.GrownFrom != null;
        if (!isPiece && prefab.Length > 0)
        {
            throw new ScriptException("", "A block is no prefab.", "Use \"place-prefab\" on a level.");
        }

        var made = script.Change.Make(new ScriptShape(middle, size, material, @class, prefab, needsRoom), string.IsNullOrWhiteSpace(called) ? name : name.Child(called));
        return (at.ToWorld(Pose.At(new Vector3(0, size.Y, 0))), made);
    }

    [ScriptBox("place-prefab", "Puts a copy of a prefab into the level. While the level plays, the scripts in it begin in the next moment. Boxes after it can already move the copy or tell it something.", Acts = true, Output = "copy")]
    public static ScriptBlock Place(IScript script, [Value("The file, such as \"prefabs/flower.prefab\".")] string prefab, [Value("Where its origin comes, and how it is turned.")] Pose at,
        [Value("Only when nothing is there.")] bool needsRoom = false)
    {
        return script.Change.Make(new ScriptShape(at, Vector3.One, "", "", prefab, needsRoom), default);
    }

    [ScriptBox("own-block", "The object or group that the script is on.", Output = "block")]
    public static ScriptBlock Own(IScript script)
    {
        return script.Self;
    }

    [ScriptBox("find-block", "An object by its name, or none. A script in a prefab finds what is in its own copy first.", Output = "block")]
    public static ScriptBlock Find(IScript script, [Value("Its name.")] string name)
    {
        return script.Find(name);
    }

    [ScriptBox("show-block", "Shows a block at a place, for as long as it is asked to every time.", Acts = true)]
    public static void Show(IScript script, [Value("Its middle, and how it is turned.")] Pose at, [Value("In metres.", Min = 0.001, Unit = "m")] double wide = 1, [Value("In metres.", Min = 0.001, Unit = "m")] double high = 1,
        [Value("In metres.", Min = 0.001, Unit = "m")] double deep = 1, [Value("What it is made of.")] string material = "", [Value("A class such as \"light\".")] string @class = "")
    {
        script.Change.Show(new ScriptShape(at, new Vector3((float)wide, (float)high, (float)deep), material, @class));
    }

    [ScriptBox("move-block", "Moves a block, and turns it.", Acts = true)]
    public static void Move(IScript script, ScriptBlock block, [Value("Its middle, and how it is turned.")] Pose to, [Value("Only when nothing is there.")] bool needsRoom = false)
    {
        script.Change.Move(block, to, needsRoom);
    }

    [ScriptBox("remove-block", "Takes a block away.", Acts = true)]
    public static void Remove(IScript script, ScriptBlock block)
    {
        script.Change.Remove(block);
    }

    [ScriptBox("set-material", "Gives a block another material.", Acts = true)]
    public static void SetMaterial(IScript script, ScriptBlock block, [Value("What it is made of then.")] string material)
    {
        script.Change.SetMaterial(block, material);
    }

    [ScriptBox("set-class", "Gives an object another class.", Acts = true)]
    public static void SetClass(IScript script, ScriptBlock block, [Value("Such as \"light\".")] string @class)
    {
        script.Change.SetClass(block, @class);
    }

    [ScriptBox("set-property", "Sets a property of an object.", Acts = true)]
    public static void SetProperty(IScript script, ScriptBlock block, [Value("Its name.")] string property, [Value("What it is then.")] double to)
    {
        script.Change.SetProperty(block, property, to);
    }

    [ScriptBox("property-of", "A number that an object carries.")]
    public static double PropertyOf(IScript script, ScriptBlock block, [Value("Its name.")] string property, [Value("What it is when the object has no such property.")] double otherwise = 0)
    {
        return script.Find(block)?.Properties[property] is { } text && double.TryParse(text.Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : otherwise;
    }

    [ScriptBox("about-block", "What there is to know about an object. When it is gone, all of it is empty.")]
    public static (bool Exists, string Name, string Material, string Class, string Group) About(IScript script, ScriptBlock block)
    {
        return script.Find(block) is { } found ? (true, found.Name, found.Material, found.Class, found.Group) : (false, "", "", "", "");
    }

    [ScriptBox("is-something-at", "Whether an object is at a place.")]
    public static bool IsSomethingAt(IScript script, [Value("Where to look.")] Pose at, [Value("How far around it, in metres.", Min = 0.001, Unit = "m")] double within = 0.05, ScriptBlock except = default,
        [Value(OfClass)] string @class = "", [Value(Others)] bool others = false)
    {
        return @class.Length == 0 && !others ? script.IsSomethingIn(Around(at, within), except) : Those(script, at, within, except, "", @class, others).Any();
    }

    [ScriptBox("blocks-at", "The objects at a place.", Output = "blocks")]
    public static ScriptList<ScriptBlock> At(IScript script, [Value("Where to look.")] Pose at, [Value("How far around it, in metres.", Min = 0.001, Unit = "m")] double within = 0.05,
        [Value(OfClass)] string @class = "", [Value(Others)] bool others = false)
    {
        return @class.Length == 0 && !others ? script.BlocksIn(Around(at, within))
            : new ScriptList<ScriptBlock>([.. Those(script, at, within, default, "", @class, others).Select(found => new ScriptBlock(found.Number))]);
    }

    [ScriptBox("blocks-beside", "The objects around another one. It counts from the box around it, and not from its middle.", Output = "blocks")]
    public static ScriptList<ScriptBlock> Beside(IScript script, ScriptBlock block, [Value("How far from its sides, in metres.", Min = 0.001, Unit = "m")] double within = 1,
        [Value("Only those of this material. Empty for all.")] string material = "", [Value(OfClass)] string @class = "")
    {
        if (script.Find(block) is not { } middle)
        {
            return ScriptList<ScriptBlock>.Empty;
        }

        var reach = new Vector3((float)within, (float)within, (float)within);
        var found = script.BlocksIn(new LevelBounds(middle.Bounds.Min - reach, middle.Bounds.Max + reach), block);
        return material.Length == 0 && @class.Length == 0 ? found
            : new ScriptList<ScriptBlock>([.. found.Where(other => script.Find(other) is { } one && (material.Length == 0 || one.Material == material) && (@class.Length == 0 || one.Class == @class))]);
    }

    [ScriptBox("nearest-block", "The object whose middle is nearest to a place, or none.", Output = "block")]
    public static ScriptBlock Nearest(IScript script, [Value("Where to look.")] Pose at, [Value("How far around it, in metres.", Min = 0.001, Unit = "m")] double within = 10, [Value("Only those of this material. Empty for all.")] string material = "",
        [Value(OfClass)] string @class = "", [Value(Others)] bool others = false)
    {
        // The first of several that are equally far, and they come in a fixed order.
        return Those(script, at, within, default, material, @class, others)
            .MinBy(block => (block.Pose.Position - at.Position).LengthSquared()) is { } found ? new ScriptBlock(found.Number) : ScriptBlock.None;
    }

    private static IEnumerable<WorldObject> Those(IScript script, Pose at, double within, ScriptBlock except, string material, string @class, bool others)
    {
        // What belongs to the script: the object it is on, and all others of the same copy.
        var (own, copy) = (script.Self, script.Find(script.Self)?.In);
        return script.BlocksIn(Around(at, within), except).Select(script.Find).OfType<WorldObject>()
            .Where(block => (material.Length == 0 || block.Material == material) && (@class.Length == 0 || block.Class == @class) && (!others || (block.Number != own.Number && (copy == null || block.In != copy))));
    }

    private static LevelBounds Around(Pose at, double within)
    {
        var reach = new Vector3((float)within, (float)within, (float)within);
        return new LevelBounds(at.Position - reach, at.Position + reach);
    }
}
