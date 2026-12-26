//
// ScriptFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>What one part of the work wants to change. The parts are put together in their order, whichever core was faster.</summary>
internal sealed class ScriptPart
{
    private readonly Dictionary<(int Run, int Block, WorldRequestKind Kind, string What), int> _latest = [];

    /// <summary>What was added to variables of the script.</summary>
    public double[] Adds = [];

    /// <summary>Its place among the parts of the moment.</summary>
    public int Index;

    /// <summary>What to say to others.</summary>
    public List<ScriptSignal> Signals
    {
        get;
    } = [];

    /// <summary>What joints should do from now on.</summary>
    public List<(string Joint, JointChange Change, double Number)> Joints
    {
        get;
    } = [];

    public List<WorldRequest> Requests
    {
        get;
    } = [];

    public List<(string Box, WorldShape Shape)> Shows
    {
        get;
    } = [];

    public List<GrownPiece> Pieces
    {
        get;
    } = [];

    /// <summary>What was set in other cells than the own one, by variable.</summary>
    public Dictionary<int, CellWrites> Cells
    {
        get;
    } = [];

    /// <summary>What was added to other cells.</summary>
    public List<(int Variable, int Cell, double By)> CellAdds
    {
        get;
    } = [];

    /// <summary>What happens to cells that belong to the level, other than the own one.</summary>
    public List<SharedWrite> Shared
    {
        get;
    } = [];

    /// <param name="variables">How many the script has now.</param>
    public void Clear(int variables)
    {
        if (Adds.Length == variables)
        {
            Array.Clear(Adds);
        }
        else
        {
            Adds = new double[variables];
            Cells.Clear();
        }

        Requests.Clear();
        Shows.Clear();
        Pieces.Clear();
        Signals.Clear();
        Joints.Clear();
        CellAdds.Clear();
        Shared.Clear();
        _latest.Clear();
        foreach (var output in Cells.Values)
        {
            output.Clear();
        }
    }

    /// <summary>Of two changes that one run makes to the same thing, the later one counts.</summary>
    public void Ask(int run, in WorldRequest request)
    {
        if (request.Kind == WorldRequestKind.Push)
        {
            Requests.Add(request); // Every push counts.
            return;
        }

        var key = (run, request.Block, request.Kind, request.Kind is WorldRequestKind.Property or WorldRequestKind.Value ? request.Text : "");
        if (_latest.TryGetValue(key, out var index))
        {
            Requests[index] = request;
            return;
        }

        _latest.Add(key, Requests.Count);
        Requests.Add(request);
    }
}

/// <summary>What the code of a script works with. Every core has its own.</summary>
/// <remarks>The fields are read and written by the code that <see cref="BodyCompiler" /> makes.</remarks>
internal sealed class ScriptFrame : IScript, IScriptChanges
{
    // Metres in a second, and as a turn radians.
    private const float HardestPush = 1000;

    /// <summary>For variables of the level: what is added to the cells, by variable.</summary>
    public readonly Array?[] Adds;

    /// <summary>The cells as they were before this moment, by variable.</summary>
    public readonly Array?[] Cells;

    public readonly Delegate[] Functions;

    /// <summary>For variables of the level: 1 for the cells that are set, by variable.</summary>
    public readonly byte[]?[] Marks;

    /// <summary>The cells as they will be, by variable.</summary>
    public readonly Array?[] Next;

    /// <summary>The variables of the script.</summary>
    public readonly Slot?[] Slots;

    /// <summary>For boxes that look at many cells.</summary>
    public readonly object?[] Views;

    private readonly ScriptProgram _program;
    private readonly ScriptSimulation _run;
    private readonly int _steps;
    private readonly int _calls;
    private List<int>? _found;

    /// <summary>The box that is running, as a number of <see cref="ScriptProgram.Labels" />. For messages.</summary>
    public int Box;

    /// <summary>How many functions are inside each other.</summary>
    public int Depth;

    /// <summary>The numbers of the blocks that an event runs for.</summary>
    public int[] Ids = [];

    /// <summary>How many steps this run of the event still has.</summary>
    public int Left;

    /// <summary>The cell or block that the event runs for, or -1.</summary>
    public int Own;

    /// <summary>The object that the script is on, or none.</summary>
    public readonly ScriptBlock OwnObject;

    /// <summary>What has made the event happen, or null.</summary>
    public ScriptSignal? News;

    /// <summary>For chance: another one for every event and moment.</summary>
    public ulong Seed;

    public ScriptPart Part = null!;

    /// <summary>Where the code that tells what it does writes that down. No other code looks at it.</summary>
    public ScriptTracer.Steps Steps = null!;

    public ScriptFrame(ScriptSimulation run, ScriptProgram program, Slot?[] slots, Array?[] cells, Array?[] next, byte[]?[]? marks = null, Array?[]? adds = null)
    {
        _run = run;
        _program = program;
        _steps = run.Limits.StepsPerRun;
        _calls = run.Limits.Calls;
        OwnObject = run.Home?.Self ?? ScriptBlock.None;
        Functions = program.Functions;
        Slots = slots;
        Cells = cells;
        Next = next;
        (Marks, Adds) = (marks ?? [], adds ?? []);
        Views = [.. program.Views.Select(ViewOf)];
        Forgets = [.. Views.OfType<object>().Select(view => view.GetType().GetMethod(nameof(ScriptCells<int>.Forget))!.CreateDelegate<Action>(view))];
    }

    private object? ViewOf(CheckedValue.AllCells view)
    {
        return view.Variable < 0 ? null // Nobody has said which.
            : _program.Script.Variables[view.Variable].IsShared ? Activator.CreateInstance(view.Clr, _run.Links!.View(view.Variable), 0)
            : Activator.CreateInstance(view.Clr, _run.Grid!, _program.Script.Variables[view.Variable].Layer);
    }

    /// <summary>Tells the views that cells have changed.</summary>
    public Action[] Forgets
    {
        get;
    }

    /// <summary>For events that skip empty cells.</summary>
    public NearCells? Near;

    /// <summary>Whether it is in the code of a script right now.</summary>
    public volatile bool IsWorking;

    public string Label => _program.Labels[Box];

    public double Time => PlayTime.ToSeconds(_run.Now);

    public double Beat => _program.Script.Beat;

    public CellGridInfo Grid => _run.Grid?.Info ?? throw Mistake("The script has no grid.", "Add one to its first line: \"grid\":{\"size\":[32,1,32],\"cell\":1}.");

    public bool IsGridOfLevel => _program.Script.GridName.Length > 0;

    public GrownFrom? GrownFrom => _run.GrownFrom;

    public CancellationToken Stopping => _run.Stopping;

    public IScriptChanges Change => this;

    public ScriptBlock Self => OwnObject;

    public ScriptSignal? Signal => News;

    // ---------------------------------------------------------------------------------------------------------
    // For the code
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Before every run of an event.</summary>
    public void Begin(int own)
    {
        Own = own;
        Left = _steps;
        Depth = 0;
    }

    /// <summary>Only in code that tells what it does: a white wire that was used.</summary>
    public void Went(string box, string way)
    {
        Steps.Ways.Add((box, way));
    }

    /// <summary>Only in code that tells what it does: what an output gave.</summary>
    public void Gave(string box, string output, object value)
    {
        Steps.Values[(box, output)] = value;
    }

    /// <summary>Before every round of a loop.</summary>
    public void Step(int box)
    {
        Box = box;
        if (--Left < 0 || (Left & 1023) == 0)
        {
            Look();
        }
    }

    /// <summary>Before every call of a function.</summary>
    public void Enter(int box)
    {
        Step(box);
        if (++Depth > _calls || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw Mistake($"{Math.Min(Depth, _calls)} functions are inside each other.", "Does a function call itself without end? Let it stop, for example with \"if\" and a number that gets smaller.");
        }
    }

    public Pose PlaceOf(ScriptCell cell)
    {
        return cell.IsNone ? Pose.Identity : Pose.At(Grid.PoseOf(cell.Number).Position);
    }

    public Pose PlaceOf(ScriptBlock block)
    {
        return Find(block)?.Place ?? Pose.Identity;
    }

    /// <summary>For a surface: the pictures of the project.</summary>
    public Func<string, ImagePixels?> Images
    {
        get;
        init;
    } = _ => null;

    /// <summary>The colour of a picture, mixed from the four pixels around the place.</summary>
    public ScriptColor ImageAt(string file, Pose on, double width, double height)
    {
        return Images(file) is { } image ? ScriptMath.Image(image, on.Position.X / width, on.Position.Y / height) : new ScriptColor(1, 1, 1);
    }

    /// <summary>For a surface: what a variable that cells have is at the point that is looked at.</summary>
    public Func<int, double> AtPoint
    {
        get;
        init;
    } = _ => 0;

    public ScriptSurfaceCompiler.Point? At
    {
        get;
        init;
    }

    public double ReadAtPoint(int variable)
    {
        return AtPoint(variable);
    }

    /// <summary>Changes another cell of the level than the own one.</summary>
    public void Share(int variable, int cell, double value, bool isAdded)
    {
        if (cell >= 0)
        {
            CheckCount(Part.Shared.Count, _run.Limits.ThingsPerWire);
            Part.Shared.Add(new SharedWrite(variable, cell, value, isAdded));
        }
    }

    /// <summary>Sets another cell than the own one, when everybody else has run.</summary>
    public void Send(int variable, int cell, double value)
    {
        if (cell < 0)
        {
            return;
        }

        if (!Part.Cells.TryGetValue(variable, out var output))
        {
            Part.Cells.Add(variable, output = new CellWrites(_program.Script.Variables[variable].Name, _run.Limits.ThingsPerWire));
        }

        output.Add(cell, value);
    }

    public void AddTo(int variable, int cell, double by)
    {
        if (cell >= 0)
        {
            CheckCount(Part.CellAdds.Count, _run.Limits.ThingsPerWire);
            Part.CellAdds.Add((variable, cell, by));
        }
    }

    private void Look()
    {
        if (Left < 0)
        {
            throw Mistake(string.Create(CultureInfo.InvariantCulture, $"It has gone on for {_steps} rounds and calls of functions in one run."), $"Does it ever end? {RunLimits.Hint}");
        }

        Stopping.ThrowIfCancellationRequested();
    }

    // ---------------------------------------------------------------------------------------------------------
    // For boxes in C#
    // ---------------------------------------------------------------------------------------------------------

    public WorldObject? Find(ScriptBlock block)
    {
        return block.IsNone ? null : _run.World.Find(block.Number);
    }

    public ScriptBlock Find(string name)
    {
        return new ScriptBlock(_run.World.Find(name));
    }

    /// <summary>What a box points at, by its number.</summary>
    public ScriptBlock ItemAt(int index)
    {
        var number = _run.ItemAt(index);
        return number >= 0 ? new ScriptBlock(number) : throw MissingItem(_program.Script.Items[index] with { Box = Label });
    }

    /// <summary>What to say when nothing is there any more that a script points at.</summary>
    public static ScriptException MissingItem(CheckedItem item)
    {
        return new ScriptException(item.Box, item.Name.Length == 0 ? "What it points at is not here." : $"It points at \"{item.Name}\", which is not here.", "It was deleted, or the script is used somewhere else. Point it at something else, or give something this name.");
    }

    public T Get<T>(ScriptBlock item, string property, T otherwise)
    {
        if (Find(item) is not { } found)
        {
            return otherwise;
        }

        var known = PropertyOf(property);
        var home = _run.Home;
        return known.Read(known.IsMeasured ? new MeasuredItem(found, home == null ? null : () => home.Joint(item)) : found) is { } value ? value.As<T>() : otherwise;
    }

    private ItemProperty PropertyOf(string name)
    {
        return _program.Script.FindProperty(name) ?? throw Mistake($"There is no property \"{name}\".", "Its module is gone, or it has another name now.");
    }

    void IScriptChanges.Set<T>(ScriptBlock item, string property, T value)
    {
        CheckGrows();
        var known = PropertyOf(property);
        if (known.WhyFixed is { } fixedWhy)
        {
            throw Mistake($"A script cannot set \"{property}\". {fixedWhy}", null);
        }

        var wanted = PropertyValue.From(value);
        if (known.Problem(wanted) is { } problem)
        {
            throw Mistake(problem, null);
        }

        wanted = known.Within(wanted);
        if (NewBlocks.PlaceOf(item) != null)
        {
            Ask(item, number => new WorldRequest(WorldRequestKind.Value, Label, number, Text: property) { Property = known, Value = wanted });
            return;
        }

        if (Find(item) is not { } found)
        {
            return;
        }

        var change = !known.Fits(found) || (found is { IsOnlyPointedAt: true, In: not null } && known.Part.Length > 0) ? null : known.Change(found, wanted);
        switch (change)
        {
            case null:
                throw Mistake($"\"{found.Name}\" cannot have another \"{property}\".", found is { IsOnlyPointedAt: true, In: not null } ? "It is in a copy of a prefab, and joints only work in the level itself." : "It is not something that has this.");
            case ItemChange.Put put:
                Change.Move(item, put.Place);
                break;
            case ItemChange.Have have when have.Type == typeof(Loose):
                Change.SetLoose(item, have.Value != null, have.Value is Loose { Apart: true });
                break;
            default:
                if (change is ItemChange.Have or ItemChange.Hide or ItemChange.Grow)
                {
                    CheckPlays($"set \"{property}\"");
                }

                Ask(item, number => new WorldRequest(WorldRequestKind.Value, Label, number, Text: property) { Property = known, Value = wanted });
                break;
        }
    }

    public ScriptJoint? Joint(string name)
    {
        return _run.Home?.Joint(name);
    }

    public bool IsKeyHeld(string key)
    {
        return KeyNames.TryParse(key, out var known) ? _run.Home?.IsKeyHeld(known) == true : throw Mistake($"There is no key \"{key}\".", "For example W, Space, Up or 1.");
    }

    public ScriptList<ScriptBlock> BlocksIn(LevelBounds bounds, ScriptBlock except = default)
    {
        var found = _found ??= [];
        found.Clear();
        return _run.World.FindIn(bounds, except.Number, found) ? new ScriptList<ScriptBlock>([.. found.Select(number => new ScriptBlock(number))]) : ScriptList<ScriptBlock>.Empty;
    }

    public bool IsSomethingIn(LevelBounds bounds, ScriptBlock except = default)
    {
        return _run.World.FindIn(bounds, except.Number, null);
    }

    public SurfacePoint? On(Vector3 point, Vector3 along = default)
    {
        return IsFinite(point) && IsFinite(along) ? _run.Home is { } home ? home.On(point, along) : _run.On.Find(point, along) : throw Mistake("It looks for a place on something, and needs finite numbers for that.", null);
    }

    void IScriptChanges.Move(ScriptBlock block, Pose place, bool needsRoom)
    {
        CheckPlace(place);
        Ask(block, number => new WorldRequest(WorldRequestKind.Move, Label, number, new UprightPose(place.Position, UprightPose.DirectionOf(place.Rotation)), needsRoom) { Turn = place.Rotation });
    }

    void IScriptChanges.Remove(ScriptBlock block)
    {
        Ask(block, number => new WorldRequest(WorldRequestKind.Remove, Label, number));
    }

    void IScriptChanges.SetMaterial(ScriptBlock block, string material)
    {
        Ask(block, number => new WorldRequest(WorldRequestKind.Material, Label, number, Text: material));
    }

    void IScriptChanges.SetClass(ScriptBlock block, string className)
    {
        Ask(block, number => new WorldRequest(WorldRequestKind.Class, Label, number, Text: className));
    }

    void IScriptChanges.SetProperty(ScriptBlock block, string property, double value)
    {
        if (string.IsNullOrWhiteSpace(property) || !double.IsFinite(value))
        {
            throw Mistake($"The property \"{property}\" cannot be {value.ToString(CultureInfo.InvariantCulture)}.", "It needs a name and a finite number.");
        }

        Ask(block, number => new WorldRequest(WorldRequestKind.Property, Label, number, Text: property, Number: value));
    }

    ScriptBlock IScriptChanges.Make(ScriptShape shape, PieceName name)
    {
        CheckShape(shape);
        if (_run.GrownFrom == null)
        {
            CheckCount(Part.Requests.Count, _run.Limits.WaitingThings);
            Part.Requests.Add(new WorldRequest(WorldRequestKind.Place, Label, Shape: ToWorld(shape)));
            return NewBlocks.Of(Part.Index, Part.Requests.Count - 1) ?? throw Mistake("It makes too many things at once.", "Make them one after the other, or fewer larger ones.");
        }

        if (name.Path.Length > PieceName.Longest)
        {
            throw Mistake("The name of a piece has become too long.", "Is it growing without end?");
        }

        if (Part.Pieces.Count >= _run.Limits.Pieces)
        {
            throw TooManyPieces(Label);
        }

        // The place of a piece is the middle of its underside.
        var below = shape.Place.ToWorld(Pose.At(new Vector3(0, shape.Size.Y * -0.5f, 0)));
        Part.Pieces.Add(new GrownPiece(Label, new SpaceForm(below, shape.Size, name.IsEmpty ? new PieceName("piece") : name), shape.Prefab, shape.Material));
        return ScriptBlock.None;
    }

    void IScriptChanges.Tell(ScriptSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        CheckGrows();
        CheckCount(Part.Signals.Count, _run.Limits.WaitingThings);
        Part.Signals.Add(signal.From.IsNone ? signal with { From = OwnObject } : signal);
    }

    void IScriptChanges.SetSpeed(string joint, double speed)
    {
        SetJoint(joint, JointChange.Speed, speed);
    }

    void IScriptChanges.SetPlace(string joint, double place)
    {
        SetJoint(joint, JointChange.Place, place);
    }

    void IScriptChanges.SetFriction(string joint, double friction)
    {
        SetJoint(joint, JointChange.Friction, friction);
    }

    private void SetJoint(string joint, JointChange change, double number)
    {
        if (_run.Home == null)
        {
            throw Mistake("Only a script on an object can change what a joint does, because joints only move while the level plays.", "Put the script on an object with the operation add_script of level-edit.");
        }

        if (!double.IsFinite(number) || (change == JointChange.Friction && number < 0))
        {
            throw Mistake(change == JointChange.Friction ? "A friction needs a number that is 0 or more." : change == JointChange.Place ? "A place needs a finite number." : "A speed needs a finite number.", null);
        }

        if (_run.Home.Joint(joint) is not { } known)
        {
            throw Mistake($"There is no joint \"{joint}\".", "It needs the name of a joint of the level.");
        }

        if (change != JointChange.Friction && known.Speed == null)
        {
            throw Mistake($"There is no joint \"{joint}\" with a motor.", "It needs the name of a joint of the level, and that joint a motor.");
        }

        Part.Joints.Add((joint, change, number));
    }

    void IScriptChanges.SetLoose(ScriptBlock block, bool isLoose, bool apart)
    {
        CheckPlays("make something loose");
        Ask(block, number => new WorldRequest(WorldRequestKind.Loose, Label, number) { Loose = new WorldLoose(isLoose, isLoose && apart) });
    }

    void IScriptChanges.Push(ScriptBlock block, Vector3 speed, Vector3 turning)
    {
        CheckPlays("push something");
        if (!IsFinite(speed) || !IsFinite(turning) || Math.Max(speed.Length(), turning.Length()) > HardestPush)
        {
            throw Mistake("It pushes too hard.", string.Create(CultureInfo.InvariantCulture, $"Use at most {HardestPush} metres in a second."));
        }

        Ask(block, number => new WorldRequest(WorldRequestKind.Push, Label, number) { Push = new WorldPush(speed, turning) });
    }

    private void CheckPlays(string what)
    {
        if (_run.Home == null)
        {
            throw Mistake($"Only a script on an object can {what}, because that only counts while the level plays.", "Put the script on an object with the operation add_script of level-edit.");
        }
    }

    void IScriptChanges.Show(ScriptShape shape)
    {
        CheckShape(shape);
        if (_run.GrownFrom != null)
        {
            throw Mistake("It shows something for a while, but a living thing only consists of its own pieces.", "Use \"make-block\".");
        }

        CheckCount(Part.Shows.Count, _run.Limits.WaitingThings);
        Part.Shows.Add((Label, ToWorld(shape)));
    }

    public ScriptException TooManyPieces(string box)
    {
        return new ScriptException(box, $"It would grow more than {_run.Limits.Pieces} pieces.", $"Let it split less often or stop earlier. {RunLimits.Hint}");
    }

    private void CheckGrows()
    {
        if (_run.GrownFrom != null)
        {
            throw Mistake("It wants to change the level, but a living thing only consists of its own pieces.", null);
        }
    }

    private void Ask(ScriptBlock block, Func<int, WorldRequest> request)
    {
        CheckGrows();
        if (NewBlocks.PlaceOf(block) is var (part, index))
        {
            // It is made in this moment, so it is made like this.
            if (part == Part.Index && index < Part.Requests.Count)
            {
                Part.Requests[index] = NewBlocks.With(Part.Requests[index], request(block.Number));
            }

            return;
        }

        // One that is gone already needs no change.
        if (!block.IsNone && _run.World.Find(block.Number) != null)
        {
            CheckCount(Part.Requests.Count, _run.Limits.WaitingThings);
            Part.Ask(Own, request(block.Number));
        }
    }

    private static WorldShape ToWorld(in ScriptShape shape)
    {
        var turn = shape.Place.Rotation;
        var direction = UprightPose.DirectionOf(turn);

        // An upright block has no tilt to remember.
        return new WorldShape(new UprightPose(shape.Place.Position, direction), shape.Size, shape.Material, shape.Class, shape.NeedsRoom) { Turn = turn.X == 0 && turn.Z == 0 ? null : turn, Prefab = shape.Prefab };
    }

    private void CheckCount(int count, int most)
    {
        if (count >= most)
        {
            throw Mistake($"It wants more than {most} things at once.", RunLimits.Hint);
        }

        if ((count & 255) == 255)
        {
            Stopping.ThrowIfCancellationRequested();
        }
    }

    private void CheckPlace(Pose place)
    {
        var turn = place.Rotation;
        if (!IsFinite(place.Position) || !float.IsFinite(turn.X + turn.Y + turn.Z + turn.W))
        {
            throw Mistake("A place needs finite numbers.", null);
        }
    }

    private void CheckShape(in ScriptShape shape)
    {
        CheckPlace(shape.Place);
        var size = shape.Size;
        if (shape.Prefab.Length > 0 && _run.GrownFrom == null)
        {
            return; // A copy has the size of its prefab.
        }

        if (!IsFinite(size) || size.X < 0.001 || size.Y < 0.001 || size.Z < 0.001)
        {
            throw Mistake("A block is at least 1 mm large in every direction.", "Give it a size, or stop before it gets this small.");
        }
    }

    private static bool IsFinite(Vector3 vector)
    {
        return float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
    }

    private ScriptException Mistake(string message, string? hint)
    {
        return new ScriptException(Label, message, hint);
    }
}
