using System;
using System.Collections.Generic;
using Fluint.Editor.Base.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class ToolManagerTests
{
    // Writes what happens to it into a shared journal, and can be told to consume input.
    private sealed class RecordingTool : ITool
    {
        private readonly List<string> _journal;
        private readonly string _name;

        public RecordingTool(string name, List<string> journal, bool alwaysOn = false)
        {
            _name = name;
            _journal = journal;
            AlwaysOn = alwaysOn;
        }

        public bool AlwaysOn
        {
            get;
        }

        public Action<InputFrame> OnTick
        {
            get;
            set;
        }

        public bool SawLeftPress
        {
            get;
            private set;
        }

        public bool SawKeyA
        {
            get;
            private set;
        }

        public Vector2 LastPointer
        {
            get;
            private set;
        }

        public void Activate(IViewportContext context) => _journal.Add($"activate {_name}");
        public void Deactivate(IViewportContext context) => _journal.Add($"deactivate {_name}");

        public void Tick(IViewportContext context, InputFrame input)
        {
            _journal.Add($"tick {_name}");
            SawLeftPress = input.IsMouseButtonJustPressed(MouseButton.Left);
            SawKeyA = input.IsKeyJustPressed(Key.A);
            LastPointer = input.Pointer;
            OnTick?.Invoke(input);
        }
    }

    private sealed class RecordingLayer : IInputLayer
    {
        private readonly List<string> _journal;

        public RecordingLayer(List<string> journal)
        {
            _journal = journal;
        }

        public Action<InputFrame> OnTick
        {
            get;
            set;
        }

        public void Tick(IViewportContext context, InputFrame input)
        {
            _journal.Add("tick gizmo");
            OnTick?.Invoke(input);
        }
    }

    private sealed class RecordingModal : IModalOperation
    {
        private readonly List<string> _journal;

        public RecordingModal(List<string> journal)
        {
            _journal = journal;
        }

        public bool KeepRunning
        {
            get;
            set;
        } = true;

        public bool SawLeftPress
        {
            get;
            private set;
        }

        public bool Tick(IViewportContext context, InputFrame input)
        {
            _journal.Add("tick modal");
            SawLeftPress = input.IsMouseButtonJustPressed(MouseButton.Left);
            return KeepRunning;
        }

        public void Cancel(IViewportContext context) => _journal.Add("cancel modal");
    }

    private sealed class Rig
    {
        public readonly List<string> Journal = [];
        public readonly FakeViewport Viewport = new();
        public readonly RecordingTool Select;
        public readonly RecordingTool Edit;
        public readonly RecordingTool Camera;
        public readonly RecordingLayer Gizmo;
        public readonly ToolManager Manager;

        public Rig()
        {
            Select = new RecordingTool("select", Journal);
            Edit = new RecordingTool("edit", Journal);
            Camera = new RecordingTool("camera", Journal, alwaysOn: true);
            Gizmo = new RecordingLayer(Journal);

            Manager = Viewport.StartTools([Select, Edit, Camera], Select);
            Manager.AddGizmo(Gizmo);
            Journal.Clear();
        }
    }

    // ── Activation ───────────────────────────────────────────────────────

    [Fact]
    public void Start_ActivatesAlwaysOnTools_ThenTheInitialTool()
    {
        var journal = new List<string>();
        var viewport = new FakeViewport();
        var select = new RecordingTool("select", journal);
        var edit = new RecordingTool("edit", journal);
        var camera = new RecordingTool("camera", journal, alwaysOn: true);

        var manager = viewport.StartTools([select, edit, camera], select);

        Assert.Equal(["activate camera", "activate select"], journal);
        Assert.Same(select, manager.ActiveTool);
    }

    [Fact]
    public void Tools_ListsOnlyTheSelectableTools()
    {
        var rig = new Rig();

        Assert.Equal([rig.Select, rig.Edit], rig.Manager.Tools);
    }

    [Fact]
    public void OnlyTheActiveTool_AndAlwaysOnTools_ReceiveTicks()
    {
        var rig = new Rig();

        rig.Viewport.Step();

        Assert.Contains("tick select", rig.Journal);
        Assert.Contains("tick camera", rig.Journal);
        Assert.DoesNotContain("tick edit", rig.Journal);
    }

    [Fact]
    public void Activate_DeactivatesTheOldTool_ThenActivatesTheNewOne()
    {
        var rig = new Rig();
        ITool announced = null;
        rig.Manager.ActiveToolChanged += tool => announced = tool;

        rig.Manager.Activate(rig.Edit);

        Assert.Equal(["deactivate select", "activate edit"], rig.Journal);
        Assert.Same(rig.Edit, rig.Manager.ActiveTool);
        Assert.Same(rig.Edit, announced);

        rig.Journal.Clear();
        rig.Viewport.Step();

        Assert.Contains("tick edit", rig.Journal);
        Assert.DoesNotContain("tick select", rig.Journal);
    }

    [Fact]
    public void Activate_TheToolThatIsAlreadyActive_DoesNothing()
    {
        var rig = new Rig();

        rig.Manager.Activate(rig.Select);

        Assert.Empty(rig.Journal);
    }

    [Fact]
    public void Activate_RejectsAlwaysOnAndUnknownTools()
    {
        var rig = new Rig();
        var stranger = new RecordingTool("stranger", rig.Journal);

        Assert.Throws<ArgumentException>(() => rig.Manager.Activate(rig.Camera));
        Assert.Throws<ArgumentException>(() => rig.Manager.Activate(stranger));
        Assert.Throws<ArgumentException>(() => rig.Manager.Activate(null));
        Assert.Same(rig.Select, rig.Manager.ActiveTool);
    }

    [Fact]
    public void Activate_CancelsARunningModalOperation()
    {
        var rig = new Rig();
        var modal = new RecordingModal(rig.Journal);
        rig.Manager.TryBeginModal(modal);

        rig.Manager.Activate(rig.Edit);

        Assert.Equal(["cancel modal", "deactivate select", "activate edit"], rig.Journal);
        Assert.Null(rig.Manager.Modal);
    }

    // ── Order ────────────────────────────────────────────────────────────

    [Fact]
    public void Tick_RunsGizmo_ThenModal_ThenActiveTool_ThenAlwaysOn()
    {
        var rig = new Rig();
        rig.Manager.TryBeginModal(new RecordingModal(rig.Journal));

        rig.Viewport.Step();

        Assert.Equal(["tick gizmo", "tick modal", "tick select", "tick camera"], rig.Journal);
    }

    // ── Consumption ──────────────────────────────────────────────────────

    [Fact]
    public void UnconsumedPress_ReachesEveryLayer()
    {
        var rig = new Rig();
        rig.Viewport.Input.Press(MouseButton.Left);

        rig.Viewport.Step();

        Assert.True(rig.Select.SawLeftPress);
        Assert.True(rig.Camera.SawLeftPress);
    }

    [Fact]
    public void GizmoThatConsumesTheMouse_HidesThePressFromToolsBelow()
    {
        var rig = new Rig();
        rig.Gizmo.OnTick = input => input.ConsumeMouse();
        rig.Viewport.Input.Press(MouseButton.Left).Press(Key.A);

        rig.Viewport.Step();

        Assert.False(rig.Select.SawLeftPress);
        Assert.False(rig.Camera.SawLeftPress);
        Assert.True(rig.Select.SawKeyA); // only the mouse was taken
    }

    [Fact]
    public void ActiveToolThatConsumes_HidesInputFromAlwaysOnTools()
    {
        var rig = new Rig();
        rig.Select.OnTick = input => input.ConsumeAll();
        rig.Viewport.Input.Press(MouseButton.Left).Press(Key.A);

        rig.Viewport.Step();

        Assert.True(rig.Select.SawLeftPress);
        Assert.False(rig.Camera.SawLeftPress);
        Assert.False(rig.Camera.SawKeyA);
    }

    [Fact]
    public void ConsumedInput_IsStillVisibleThroughRaw()
    {
        var rig = new Rig();
        var rawSawPress = false;
        rig.Gizmo.OnTick = input => input.ConsumeAll();
        rig.Select.OnTick = input => rawSawPress = input.Raw.IsMouseButtonJustPressed(MouseButton.Left);
        rig.Viewport.Input.Press(MouseButton.Left);

        rig.Viewport.Step();

        Assert.True(rawSawPress);
    }

    [Fact]
    public void RunningModal_SeesInput_AndHidesAllOfItFromTools()
    {
        var rig = new Rig();
        var modal = new RecordingModal(rig.Journal);
        rig.Manager.TryBeginModal(modal);
        rig.Viewport.Input.Press(MouseButton.Left).Press(Key.A);

        rig.Viewport.Step();

        Assert.True(modal.SawLeftPress);
        Assert.False(rig.Select.SawLeftPress);
        Assert.False(rig.Select.SawKeyA);
        Assert.False(rig.Camera.SawKeyA);
    }

    [Fact]
    public void ModalThatEnds_StillOwnsTheFrameItEndsOn()
    {
        var rig = new Rig();
        var modal = new RecordingModal(rig.Journal) { KeepRunning = false };
        rig.Manager.TryBeginModal(modal);
        rig.Viewport.Input.Press(MouseButton.Left);

        rig.Viewport.Step();

        Assert.Null(rig.Manager.Modal);              // it ended...
        Assert.False(rig.Select.SawLeftPress);       // ...but its confirming click went no further

        rig.Viewport.Input.Release(MouseButton.Left);
        rig.Viewport.Step();
        rig.Viewport.Input.Press(MouseButton.Left);
        rig.Viewport.Step();

        Assert.True(rig.Select.SawLeftPress);        // the next click is the tool's again
    }

    [Fact]
    public void OnlyOneModalOperation_RunsAtATime()
    {
        var rig = new Rig();
        var first = new RecordingModal(rig.Journal);
        var second = new RecordingModal(rig.Journal);

        Assert.True(rig.Manager.TryBeginModal(first));
        Assert.False(rig.Manager.TryBeginModal(second));
        Assert.False(rig.Manager.TryBeginModal(null));
        Assert.Same(first, rig.Manager.Modal);
    }

    // ── UI comes first ───────────────────────────────────────────────────

    [Fact]
    public void MouseOutsideTheViewport_IsNotAvailable()
    {
        var rig = new Rig();
        rig.Viewport.Hovered = false;
        rig.Viewport.Input.Press(MouseButton.Left);

        rig.Viewport.Step();

        Assert.False(rig.Select.SawLeftPress);
    }

    [Fact]
    public void KeyboardWithoutFocus_IsNotAvailable_ButTheMouseStillIs()
    {
        var rig = new Rig();
        rig.Viewport.Focused = false;
        rig.Viewport.Input.Press(MouseButton.Left).Press(Key.A);

        rig.Viewport.Step();

        Assert.False(rig.Select.SawKeyA);
        Assert.True(rig.Select.SawLeftPress);
    }

    [Fact]
    public void DragThatBeganInTheViewport_KeepsTheMouse_UntilTheReleaseFrame()
    {
        var rig = new Rig();
        var held = false;
        var released = false;
        rig.Select.OnTick = input =>
        {
            held = input.IsMouseButtonHeld(MouseButton.Left);
            released = input.IsMouseButtonJustReleased(MouseButton.Left);
        };

        rig.Viewport.Input.Press(MouseButton.Left);
        rig.Viewport.Step();

        rig.Viewport.Hovered = false; // the cursor leaves the viewport mid-drag
        rig.Viewport.Step();
        Assert.True(held);

        rig.Viewport.Input.Release(MouseButton.Left);
        rig.Viewport.Step();
        Assert.True(released);

        rig.Viewport.Input.Press(MouseButton.Left); // a new press, still outside
        rig.Viewport.Step();
        Assert.False(held);
    }

    [Fact]
    public void DragThatBeganOutsideTheViewport_NeverReachesTheTools()
    {
        var rig = new Rig();
        var held = false;
        rig.Select.OnTick = input => held = input.IsMouseButtonHeld(MouseButton.Left);

        rig.Viewport.Hovered = false;
        rig.Viewport.Input.Press(MouseButton.Left);
        rig.Viewport.Step(2);

        Assert.False(held);
    }

    [Fact]
    public void Pointer_IsRelativeToTheViewportCorner()
    {
        var rig = new Rig();
        rig.Viewport.Location = new Vector2i(300, 200);
        rig.Viewport.Input.MouseLocation = new Vector2(310, 225);

        rig.Viewport.Step();

        Assert.Equal(new Vector2(10, 25), rig.Select.LastPointer);
    }
}
