//
// ExplicitDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     What a render pass draws into and how it starts. A target with a clear value starts filled with it, any
///     other target keeps what it holds.
/// </summary>
public readonly record struct PassDescription(
    ExplicitTextureView[] Colors,
    Color4?[] ColorClears,
    ExplicitTextureView Depth,
    DepthClear? DepthClear);

public readonly record struct DepthClear(float Depth, byte Stencil);

/// <summary>
///     The shared core of the backends for "explicit" APIs: Metal and Vulkan. An OpenGL driver hides three things
///     from its caller; these APIs leave them to the application, and this class is where Fluint does them.
///     <list type="number">
///         <item>
///             <b>Frames in flight.</b> Commands are collected and handed to the GPU in one go, and the CPU
///             continues with the next frame while the GPU works. Up to <see cref="SlotCount" /> submissions are on
///             their way at a time; starting another waits for the oldest.
///         </item>
///         <item>
///             <b>Lifetime.</b> Something that is disposed may still be needed by a submission the GPU has not
///             reached. <see cref="Retire" /> postpones the actual deletion until it has.
///         </item>
///         <item>
///             <b>Render passes.</b> Drawing happens inside a pass that names its targets, and a clear is
///             something a pass starts with. The contract has loose "set target" and "clear" calls instead, so a
///             pass is opened at the first draw, with the clears that came before it folded in.
///         </item>
///     </list>
/// </summary>
public abstract class ExplicitDevice : GraphicsDeviceBase
{
    public const int SlotCount = 3;
    public const int MaxColorTargets = 4;

    // Both APIs accept constant buffers at this alignment on every GPU.
    private const int UploadAlignment = 256;
    private const int UploadChunkSize = 1 << 20;
    private const int SmallestBuffer = 256;

    // Free buffers are kept for the next one who needs that size, but not for ever after something large was closed.
    private const long MostFreeBytes = 64L << 20;

    private sealed class Slot
    {
        public readonly List<BackingBuffer> Chunks = [];
        public readonly List<Action> Retired = [];
        public int Chunk;
        public int Offset;
    }

    private readonly Dictionary<int, Stack<BackingBuffer>> _freeBuffers = [];
    private readonly Slot[] _slots = new Slot[SlotCount];
    private long _freeBytes;

    // The current render target. Empty and null means the window.
    private ExplicitTextureView[] _colors = [];
    private Color4?[] _pendingColorClears = [null];
    private DepthClear? _pendingDepthClear;
    private ExplicitTextureView _depth;

    // What was cleared and not drawn into yet, nor read. Drawing into it begins with the clear, which costs nothing then.
    private readonly Dictionary<ExplicitTextureView, (Color4? Color, DepthClear? Depth)> _waitingClears = [];
    private readonly HashSet<ExplicitTextureView> _forgotten = [];

    protected ExplicitDevice(ModulePacket packet) : base(packet)
    {
        for (var i = 0; i < SlotCount; i++)
        {
            _slots[i] = new Slot();
        }
    }

    /// <summary>
    ///     Row 0 of an image is its top row in every API except OpenGL.
    /// </summary>
    public override bool IsTextureOriginBottomLeft => false;

    /// <summary>
    ///     Counts submissions; memory handed out by <see cref="Upload" /> is valid while this does not change.
    /// </summary>
    public long SubmissionIndex
    {
        get;
        private set;
    }

    /// <summary>
    ///     Which of the <see cref="SlotCount" /> sets of per-submission objects is being filled.
    /// </summary>
    protected int CurrentSlot
    {
        get;
        private set;
    }

    protected bool IsPassOpen
    {
        get;
        private set;
    }

    public override void ConfigureWindow(NativeWindowSettings settings)
    {
        // A window without any OpenGL in it.
        settings.API = ContextAPI.NoAPI;
        settings.Flags = ContextFlags.Default;
    }

    public override IReadback CreateReadback()
    {
        return new ExplicitReadback(this);
    }

    public override unsafe byte[] ReadTexture(TextureView view)
    {
        var target = CopyToBuffer((ExplicitTextureView)view, out var size);
        Flush(true);
        var pixels = new ReadOnlySpan<byte>((void*)target.Mapped, size).ToArray();
        ReturnBuffer(target);
        return pixels;
    }

    /// <summary>
    ///     Records a copy of all pixels into a buffer that the CPU can read once the GPU is done.
    /// </summary>
    /// <returns>A rented buffer.</returns>
    public abstract BackingBuffer CopyToBuffer(ExplicitTextureView source, out int size);

    /// <summary>
    ///     Whether the GPU has finished a submission, and how long it took in milliseconds if anybody knows. With <paramref name="waits" /> it
    ///     has afterwards.
    /// </summary>
    public bool HasFinished(long submission, bool waits, out double milliseconds)
    {
        if (waits && submission == SubmissionIndex)
        {
            Flush(false);
        }

        var slot = (int)(submission % SlotCount);
        var isDone = submission != SubmissionIndex && (SubmissionIndex - submission >= SlotCount || waits || IsSlotDone(slot));
        if (isDone && SubmissionIndex - submission < SlotCount)
        {
            WaitForSlot(slot);
        }

        milliseconds = isDone ? MillisecondsOf(slot) : 0;
        return isDone;
    }

    /// <summary>
    ///     The same as <see cref="WaitForSlot" />, but it only looks.
    /// </summary>
    protected abstract bool IsSlotDone(int slot);

    /// <summary>
    ///     How long the GPU has worked on the last submission from a slot that was waited for, or 0.
    /// </summary>
    protected virtual double MillisecondsOf(int slot)
    {
        return 0;
    }

    public override ICommandList CreateCommandList()
    {
        return new ExplicitCommandList(this);
    }

    #region Submission

    /// <summary>
    ///     Hands everything recorded so far to the GPU and moves on to the next slot, waiting if the GPU still uses
    ///     it. With <paramref name="wait" /> it waits until the GPU is completely done.
    /// </summary>
    protected void Flush(bool wait)
    {
        FinishPasses();
        SubmitCommands(CurrentSlot);

        if (wait)
        {
            for (var i = 0; i < SlotCount; i++)
            {
                WaitForSlot(i);
            }
        }

        SubmissionIndex++;
        CurrentSlot = (CurrentSlot + 1) % SlotCount;
        WaitForSlot(CurrentSlot);
        Recycle(_slots[CurrentSlot]);
    }

    /// <summary>
    ///     Submits the open command buffer, if there is one, and remembers in <paramref name="slot" /> how to wait
    ///     for it.
    /// </summary>
    protected abstract void SubmitCommands(int slot);

    /// <summary>
    ///     Returns once the GPU has finished the last submission made from <paramref name="slot" />.
    /// </summary>
    protected abstract void WaitForSlot(int slot);

    /// <summary>
    ///     Runs <paramref name="release" /> when the GPU can no longer be using the object it deletes.
    /// </summary>
    public void Retire(Action release)
    {
        _slots[CurrentSlot].Retired.Add(release);
    }

    private static void Recycle(Slot slot)
    {
        // Slots are waited for in the order they were submitted, so by now the GPU is also past every submission
        // made before this one.
        foreach (var release in slot.Retired)
        {
            release();
        }

        slot.Retired.Clear();
        slot.Chunk = 0;
        slot.Offset = 0;
    }

    protected override void DisposeDevice()
    {
        // Passes are abandoned: their targets are gone.
        AbandonPass();
        Flush(true);

        foreach (var slot in _slots)
        {
            Recycle(slot);

            foreach (var chunk in slot.Chunks)
            {
                chunk.Destroy();
            }

            slot.Chunks.Clear();
        }

        foreach (var free in _freeBuffers.Values)
        {
            foreach (var buffer in free)
            {
                buffer.Destroy();
            }
        }

        _freeBuffers.Clear();
        _freeBytes = 0;
    }

    #endregion

    #region Memory

    protected abstract BackingBuffer CreateBackingBuffer(int capacity);

    /// <summary>
    ///     Copies <paramref name="data" /> into memory that stays valid for the current submission. Handing it out
    ///     is a matter of moving an offset forward, so it is cheap enough to do for every draw.
    /// </summary>
    public BufferSlice Upload(ReadOnlySpan<byte> data)
    {
        var slot = _slots[CurrentSlot];

        while (true)
        {
            if (slot.Chunk == slot.Chunks.Count)
            {
                slot.Chunks.Add(CreateBackingBuffer(Math.Max(UploadChunkSize, data.Length)));
            }

            var chunk = slot.Chunks[slot.Chunk];
            if (slot.Offset + data.Length <= chunk.Capacity)
            {
                var slice = new BufferSlice(chunk, slot.Offset);
                chunk.Write(slot.Offset, data);
                slot.Offset += (data.Length + UploadAlignment - 1) & ~(UploadAlignment - 1);
                return slice;
            }

            slot.Chunk++;
            slot.Offset = 0;
        }
    }

    /// <summary>
    ///     A buffer of at least <paramref name="size" /> bytes nobody else is using. Sizes are rounded up to a power
    ///     of two so that buffers can be passed on between users.
    /// </summary>
    public BackingBuffer RentBuffer(int size)
    {
        var capacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(size, SmallestBuffer));

        if (_freeBuffers.TryGetValue(capacity, out var free) && free.Count > 0)
        {
            _freeBytes -= capacity;
            return free.Pop();
        }

        return CreateBackingBuffer(capacity);
    }

    public void ReturnBuffer(BackingBuffer buffer)
    {
        Retire(() =>
        {
            if (_freeBytes + buffer.Capacity > MostFreeBytes)
            {
                buffer.Destroy();
                return;
            }

            _freeBytes += buffer.Capacity;
            if (!_freeBuffers.TryGetValue(buffer.Capacity, out var free))
            {
                _freeBuffers.Add(buffer.Capacity, free = []);
            }

            free.Push(buffer);
        });
    }

    #endregion

    #region Render passes

    internal void SetRenderTargets(ExplicitTextureView[] colors, ExplicitTextureView depth)
    {
        if (colors.Length > MaxColorTargets)
        {
            throw new EngineApiException(BackendName, $"at most {MaxColorTargets} colour targets are supported");
        }

        // The same targets again: the pass goes on. Ending one writes the whole picture to memory, and the next one reads it back.
        if (depth == _depth && colors.AsSpan().SequenceEqual(_colors))
        {
            return;
        }

        LeavePass();

        var samples = colors.Length > 0 ? colors[0].Samples : depth?.Samples ?? 1;
        if (Array.Exists(colors, color => color.Samples != samples) || (depth != null && depth.Samples != samples))
        {
            throw new EngineApiException(BackendName, "what is drawn into together needs the same number of samples");
        }

        _colors = colors;
        _depth = depth;
        _pendingColorClears = new Color4?[IsWindowTarget ? 1 : colors.Length];
        _pendingDepthClear = null;
        for (var i = 0; i < colors.Length; i++)
        {
            if (_waitingClears.Remove(colors[i], out var clear))
            {
                _pendingColorClears[i] = clear.Color;
            }
        }

        if (depth != null && _waitingClears.Remove(depth, out var depthClear))
        {
            _pendingDepthClear = depthClear.Depth;
        }
    }

    internal void Forget(ExplicitTextureView view)
    {
        if (view != null && (view == _depth || Array.IndexOf(_colors, view) >= 0))
        {
            _forgotten.Add(view);
        }
    }

    /// <summary>
    ///     A graphics card often still has what it was allowed to forget, so using it would go well until some day it does not.
    /// </summary>
    internal void ThrowIfLost(ExplicitTextureView view)
    {
        if (view?.IsLost == true)
        {
            throw new EngineApiException(BackendName, "a target is used after its content was forgotten; it has to be cleared first");
        }
    }

    /// <summary>
    ///     Whether nobody needs what is in this target when the pass has ended.
    /// </summary>
    protected bool IsForgotten(ExplicitTextureView view)
    {
        return _forgotten.Contains(view);
    }

    private bool IsWindowTarget => _colors.Length == 0 && _depth == null;

    internal void ClearColor(ExplicitTextureView view, Color4 color)
    {
        view?.ThrowIfDisposed();

        var index = view == null ? 0 : IsWindowTarget ? view == BackBuffer ? 0 : -1 : Array.IndexOf(_colors, view);

        if (index < 0)
        {
            // Not something the current pass draws into.
            _waitingClears[view] = (color, null);
            return;
        }

        ClosePass();
        _pendingColorClears[index] = color;
    }

    internal void ClearDepth(ExplicitTextureView view, float depth, byte stencil)
    {
        view?.ThrowIfDisposed();

        if (view != null && view != _depth)
        {
            _waitingClears[view] = (null, new DepthClear(depth, stencil));
            return;
        }

        if (_depth == null)
        {
            // The current target has no depth buffer, so there is nothing to clear.
            return;
        }

        ClosePass();
        _pendingDepthClear = new DepthClear(depth, stencil);
    }

    /// <summary>
    ///     Opens a pass on the current target unless one is open, and returns what it draws into.
    /// </summary>
    private void OpenPass()
    {
        if (IsPassOpen)
        {
            return;
        }

        for (var i = 0; i < _colors.Length; i++)
        {
            _colors[i].ThrowIfDisposed();
            if (_pendingColorClears[i] == null)
            {
                ThrowIfLost(_colors[i]);
            }
        }

        _depth?.ThrowIfDisposed();

        BeginPass(new PassDescription(CurrentColors(), _pendingColorClears, _depth, _pendingDepthClear));
        IsPassOpen = true;

        Array.Clear(_pendingColorClears);
        _pendingDepthClear = null;
    }

    private ExplicitTextureView[] CurrentColors()
    {
        if (!IsWindowTarget)
        {
            return _colors;
        }

        return
        [
            (ExplicitTextureView)BackBuffer ?? throw new EngineApiException(BackendName,
                "drawing into the window is only possible between BeginFrame and EndFrame")
        ];
    }

    private void ClosePass()
    {
        if (IsPassOpen)
        {
            IsPassOpen = false;
            EndPass();
            foreach (var view in _colors)
            {
                view.IsLost = _forgotten.Contains(view);
            }
        }

        _forgotten.Clear();
    }

    /// <summary>
    ///     Ends the open pass. Clears that no draw followed wait until somebody needs what they clear.
    /// </summary>
    private void LeavePass()
    {
        if (IsWindowTarget)
        {
            if (!IsPassOpen && _pendingColorClears[0] != null)
            {
                OpenPass();
            }
        }
        else if (!IsPassOpen)
        {
            for (var i = 0; i < _colors.Length; i++)
            {
                if (_pendingColorClears[i] is { } color)
                {
                    _waitingClears[_colors[i]] = (color, null);
                }
            }

            if (_pendingDepthClear is { } depth)
            {
                _waitingClears[_depth] = (null, depth);
            }

            Array.Clear(_pendingColorClears);
            _pendingDepthClear = null;
        }

        ClosePass();
    }

    /// <summary>
    ///     Ends the open pass. Clears that no draw followed still have to happen, so they get an empty pass.
    /// </summary>
    protected internal void FinishPasses()
    {
        LeavePass();
        while (_waitingClears.Count > 0)
        {
            ClearNow(_waitingClears.Keys.First());
        }
    }

    // A pass that does nothing but start. None may be open.
    private void ClearNow(ExplicitTextureView view)
    {
        if (_waitingClears.Remove(view, out var clear))
        {
            view.IsLost = false;
            BeginPass(clear.Color is { } color ? new PassDescription([view], [color], null, null) : new PassDescription([], [], view, clear.Depth));
            EndPass();
        }
    }

    /// <summary>
    ///     Something failed in the middle of a command list: leaves a state in which the next list can work.
    /// </summary>
    internal void AbandonPass()
    {
        Array.Clear(_pendingColorClears);
        _pendingDepthClear = null;
        _waitingClears.Clear();
        ClosePass();
    }

    protected internal override void ForgetView(BackendTextureView view)
    {
        base.ForgetView(view);
        _waitingClears.Remove((ExplicitTextureView)view);

        if (_depth == view || Array.IndexOf(_colors, view) >= 0)
        {
            AbandonPass();
            _colors = [];
            _depth = null;
            _pendingColorClears = [null];
        }
    }

    internal void Draw(DrawState state, int vertexCount, int instanceCount)
    {
        if (PrepareDraw(state))
        {
            Draw(state.Topology, vertexCount, instanceCount);
        }
    }

    internal void DrawIndexed(DrawState state, int indexCount, int firstIndex, int vertexOffset)
    {
        if (PrepareDraw(state))
        {
            var indices = state.IndexBuffer;
            DrawIndexed(state.Topology, indices.Backing, indices.Is16Bit, indexCount, firstIndex, vertexOffset);
        }
    }

    /// <summary>
    ///     Gets the pass and everything bound to it ready. False when the scissor rectangle leaves nothing to draw.
    /// </summary>
    private bool PrepareDraw(DrawState state)
    {
        // A texture the GPU has just written may need to be converted before it can be read, and that is only
        // possible between passes.
        foreach (var slot in state.Pipeline.TextureSlots)
        {
            var view = state.Textures[slot] ?? throw new EngineApiException(BackendName,
                $"pass '{state.PassName}': the shader reads texture slot {slot}, but this list bound nothing there");

            view.ThrowIfDisposed();

            if (view == _depth || Array.IndexOf(_colors, view) >= 0)
            {
                throw new EngineApiException(BackendName,
                    $"pass '{state.PassName}': the texture in slot {slot} is also the render target");
            }

            if (_waitingClears.ContainsKey(view))
            {
                ClosePass();
                ClearNow(view);
            }

            if (NeedsTransitionForSampling(view))
            {
                ClosePass();
                TransitionForSampling(view);
            }
        }

        if (!IsPassOpen)
        {
            OpenPass();
            state.MarkEverythingChanged();
        }

        var colors = CurrentColors();
        state.TargetWidth = colors.Length > 0 ? colors[0].Width : _depth.Width;
        state.TargetHeight = colors.Length > 0 ? colors[0].Height : _depth.Height;

        if (state.EffectiveScissor is { Width: 0 } or { Height: 0 })
        {
            return false;
        }

        BindState(state, state.Pipeline.GetVariant(PipelineKey.For(state, colors, _depth)));
        state.MarkEverythingBound();
        return true;
    }

    protected virtual bool NeedsTransitionForSampling(ExplicitTextureView view)
    {
        return false;
    }

    protected virtual void TransitionForSampling(ExplicitTextureView view)
    {
    }

    protected abstract void BeginPass(in PassDescription pass);
    protected abstract void EndPass();

    /// <summary>
    ///     Makes the open pass draw with <paramref name="state" />. The <c>...Changed</c> flags say what is different
    ///     from the previous draw.
    /// </summary>
    protected abstract void BindState(DrawState state, ulong pipeline);

    protected abstract void Draw(PrimitiveTopology topology, int vertexCount, int instanceCount);

    protected abstract void DrawIndexed(PrimitiveTopology topology, BackingBuffer indices, bool is16Bit,
        int indexCount, int firstIndex, int vertexOffset);

    #endregion
}

/// <summary>
///     A texture view that can be drawn into or sampled by an explicit API.
/// </summary>
public abstract class ExplicitTextureView : BackendTextureView
{
    protected ExplicitTextureView(ExplicitDevice device, GraphicsResource owner, TextureViewType type, int width,
        int height, Format format, uint nativeFormat, int samples = 1)
        : base(device, owner, type, width, height, format, samples)
    {
        NativeFormat = nativeFormat;
    }

    /// <summary>
    ///     The format as the API numbers it. A native pipeline is built for exact target formats, and the window's
    ///     format has no counterpart in <see cref="Fluint.Layer.Graphics.API.Format" />.
    /// </summary>
    public uint NativeFormat
    {
        get;
    }

    /// <summary>
    ///     Whether what was drawn into it is forgotten, and nothing has cleared it since. With several samples only those are gone, and the
    ///     average can be read.
    /// </summary>
    internal bool IsLost
    {
        get;
        set;
    }
}
