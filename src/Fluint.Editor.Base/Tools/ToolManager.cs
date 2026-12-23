//
// ToolManager.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

/// <inheritdoc cref="IToolManager" />
public sealed class ToolManager : IToolManager
{
    private static readonly MouseButton[] TrackedButtons = [MouseButton.Left, MouseButton.Right, MouseButton.Middle];

    private readonly List<ITool> _alwaysOn = [];
    private readonly IViewportContext _context;
    private readonly List<IInputLayer> _gizmos = [];
    private readonly List<ITool> _tools = [];

    // True from a mouse press that began over the viewport until every button is up again. It keeps a drag
    // alive when the cursor leaves the viewport, and stops a drag that began in another panel from leaking in.
    private bool _pointerCaptured;

    public ToolManager(IViewportContext context, IEnumerable<ITool> tools)
    {
        _context = context;

        foreach (var tool in tools)
        {
            (tool.AlwaysOn ? _alwaysOn : _tools).Add(tool);
        }
    }

    public IReadOnlyList<ITool> Tools => _tools;

    public ITool ActiveTool
    {
        get;
        private set;
    }

    public IModalOperation Modal
    {
        get;
        private set;
    }

    public event Action<ITool> ActiveToolChanged;

    /// <summary>Activates the always-on tools, then <paramref name="initialTool" /> if there is one.</summary>
    public void Start(ITool initialTool)
    {
        foreach (var tool in _alwaysOn)
        {
            tool.Activate(_context);
        }

        if (initialTool is not null)
        {
            Activate(initialTool);
        }
    }

    public void Activate(ITool tool)
    {
        if (tool is null || !_tools.Contains(tool))
        {
            throw new ArgumentException("Only one of this manager's selectable tools can be activated.", nameof(tool));
        }

        if (ReferenceEquals(tool, ActiveTool))
        {
            return;
        }

        // Whatever is half-done belongs to the old tool's world; end it before the new tool sees any input.
        if (Modal is not null)
        {
            var modal = Modal;
            Modal = null;
            modal.Cancel(_context);
        }

        ActiveTool?.Deactivate(_context);
        ActiveTool = tool;
        tool.Activate(_context);

        ActiveToolChanged?.Invoke(tool);
    }

    public bool TryBeginModal(IModalOperation operation)
    {
        if (operation is null || Modal is not null)
        {
            return false;
        }

        Modal = operation;
        return true;
    }

    public void AddGizmo(IInputLayer gizmo)
    {
        _gizmos.Add(gizmo);
    }

    public void Tick(double time)
    {
        // 1. UI: what the UI wants never becomes available in the frame.
        var frame = BeginFrame(time);

        // 2. Gizmos under the cursor.
        foreach (var gizmo in _gizmos)
        {
            gizmo.Tick(_context, frame);
        }

        // 3. The running modal operation. It owns the whole frame, including the frame it ends on: the click
        //    that confirms a move must not also be a click that selects something.
        if (Modal is not null)
        {
            var modal = Modal;
            if (!modal.Tick(_context, frame) && ReferenceEquals(Modal, modal))
            {
                Modal = null;
            }

            frame.ConsumeAll();
        }

        // 4. The one active tool.
        ActiveTool?.Tick(_context, frame);

        // 5. Shortcuts and camera navigation, beneath everything.
        foreach (var tool in _alwaysOn)
        {
            tool.Tick(_context, frame);
        }
    }

    private InputFrame BeginFrame(double time)
    {
        var input = _context.InputManager;

        var anyHeld = false;
        var anyJustPressed = false;
        foreach (var button in TrackedButtons)
        {
            anyHeld |= input.IsMouseButtonHeld(button);
            anyJustPressed |= input.IsMouseButtonJustPressed(button);
        }

        if (_context.Hovered && anyJustPressed)
        {
            _pointerCaptured = true;
        }

        var mouseAvailable = _context.Hovered || _pointerCaptured;

        // Release the capture after this frame, so the frame that carries the "just released" edge still
        // reaches whoever was dragging.
        if (!anyHeld)
        {
            _pointerCaptured = false;
        }

        var pointer = input.MouseLocation - new Vector2(_context.Location.X, _context.Location.Y);

        return new InputFrame(input, _context.BindingsManager, pointer, time, mouseAvailable, _context.Focused);
    }
}
