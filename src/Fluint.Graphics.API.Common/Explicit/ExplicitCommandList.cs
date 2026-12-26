//
// ExplicitCommandList.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     Everything the next draw uses. In OpenGL this lives in the driver; here a command list collects it and the
///     backend binds what changed right before a draw.
/// </summary>
public sealed class DrawState
{
    public readonly BackendConstantBuffer[] ConstantBuffers =
        new BackendConstantBuffer[CommandRecorder.MaxConstantBufferSlots];

    public readonly GraphicsResource[] Samplers = new GraphicsResource[CommandRecorder.MaxTextureSlots];

    public readonly ExplicitStructuredBuffer[] StructuredBuffers =
        new ExplicitStructuredBuffer[CommandRecorder.MaxTextureSlots];

    public readonly ExplicitTextureView[] Textures = new ExplicitTextureView[CommandRecorder.MaxTextureSlots];

    public string PassName;
    public ExplicitPipeline Pipeline;
    public BlendState Blend;
    public DepthStencilState DepthStencil;
    public RasterizerState Rasterizer;
    public ExplicitInputLayout Layout;
    public PrimitiveTopology Topology;
    public ExplicitVertexBuffer VertexBuffer;
    public ExplicitIndexBuffer IndexBuffer;

    public Rectangle? Viewport;
    public Rectangle? Scissor;
    public int TargetWidth;
    public int TargetHeight;

    /// <summary>
    ///     A shader resource changed: a buffer, texture or sampler, or the contents of a constant buffer.
    /// </summary>
    public bool BindingsChanged = true;

    /// <summary>
    ///     The pass has just been opened, and nothing carries over from one pass to the next.
    /// </summary>
    public bool PassChanged = true;

    public void MarkEverythingChanged()
    {
        BindingsChanged = true;
        PassChanged = true;
    }

    public void MarkEverythingBound()
    {
        BindingsChanged = false;
        PassChanged = false;
    }

    public void Reset()
    {
        Array.Clear(ConstantBuffers);
        Array.Clear(Samplers);
        Array.Clear(StructuredBuffers);
        Array.Clear(Textures);
        PassName = null;
        Pipeline = null;
        Blend = null;
        DepthStencil = null;
        Rasterizer = null;
        Layout = null;
        Topology = PrimitiveTopology.TriangleList;
        VertexBuffer = null;
        IndexBuffer = null;
        Viewport = null;
        Scissor = null;
        MarkEverythingChanged();
    }

    /// <summary>
    ///     The viewport, or the whole target when none was set.
    /// </summary>
    public Rectangle EffectiveViewport => Viewport ?? new Rectangle(0, 0, TargetWidth, TargetHeight);

    /// <summary>
    ///     The scissor rectangle cut to the target, because these APIs reject one that reaches outside. Without
    ///     scissoring it is the whole target.
    /// </summary>
    public Rectangle EffectiveScissor
    {
        get
        {
            if (Scissor is not { } scissor || !Rasterizer.IsScissorEnabled)
            {
                return new Rectangle(0, 0, TargetWidth, TargetHeight);
            }

            var left = Math.Clamp(scissor.X, 0, TargetWidth);
            var top = Math.Clamp(scissor.Y, 0, TargetHeight);
            var right = Math.Clamp(scissor.X + scissor.Width, left, TargetWidth);
            var bottom = Math.Clamp(scissor.Y + scissor.Height, top, TargetHeight);
            return new Rectangle(left, top, right - left, bottom - top);
        }
    }

    public BufferSlice StructuredBuffer(int slot)
    {
        var buffer = StructuredBuffers[slot] ?? throw Missing($"structured buffer slot {slot}");
        buffer.ThrowIfDisposed();
        return new BufferSlice(buffer.Backing ?? throw Missing($"data in structured buffer slot {slot}"), 0);
    }

    private EngineApiException Missing(string what)
    {
        return new EngineApiException(Pipeline.Device.BackendName, $"pass '{PassName}': the shader needs {what}");
    }
}

/// <summary>
///     Replays a recording for an explicit API: it collects state and leaves the rest to
///     <see cref="ExplicitDevice" /> when a draw comes along.
/// </summary>
public sealed class ExplicitCommandList : CommandRecorder
{
    private readonly ExplicitDevice _device;
    private readonly DrawState _state = new();

    public ExplicitCommandList(ExplicitDevice device) : base(device)
    {
        _device = device;
    }

    protected override void Replay(ReadOnlySpan<Command> commands)
    {
        _state.Reset();

        try
        {
            foreach (ref readonly var command in commands)
            {
                Execute(in command);
            }

            // Textures are uploaded between lists, which cannot happen inside a pass.
            _device.FinishPasses();
        }
        catch
        {
            _device.AbandonPass();
            throw;
        }
    }

    private void Execute(in Command command)
    {
        var state = _state;

        switch (command.Type)
        {
            case CommandType.Begin:
                state.PassName = (string)command.Target;
                break;

            case CommandType.End:
                break;

            case CommandType.SetPipeline:
            {
                var pipeline = (ExplicitPipeline)command.Target;
                pipeline.ThrowIfDisposed();
                state.Pipeline = pipeline;
                state.Blend = pipeline.Blend;
                state.DepthStencil = pipeline.DepthStencil;
                state.Rasterizer = pipeline.Rasterizer;
                state.Layout = pipeline.Layout;
                state.Topology = pipeline.PrimitiveTopology;
                state.BindingsChanged = true;
                break;
            }

            case CommandType.SetViewport:
                state.Viewport = new Rectangle(command.A, command.B, command.C, command.D);
                break;

            case CommandType.SetScissor:
                state.Scissor = new Rectangle(command.A, command.B, command.C, command.D);
                break;

            case CommandType.SetPrimitiveTopology:
                state.Topology = (PrimitiveTopology)command.A;
                break;

            case CommandType.SetInputLayout:
                state.Layout = command.Target as ExplicitInputLayout ??
                               throw new ArgumentException("The input layout was not created by this backend.");
                break;

            case CommandType.SetBlendState:
                state.Blend = (BlendState)command.Target;
                break;

            case CommandType.SetDepthStencilState:
                state.DepthStencil = (DepthStencilState)command.Target;
                break;

            case CommandType.SetRasterizerState:
                state.Rasterizer = (RasterizerState)command.Target;
                break;

            case CommandType.SetVertexBuffer:
                state.VertexBuffer = (ExplicitVertexBuffer)command.Target;
                break;

            case CommandType.SetIndexBuffer:
                state.IndexBuffer = (ExplicitIndexBuffer)command.Target;
                break;

            case CommandType.SetConstantBuffer:
                state.ConstantBuffers[command.A] = (BackendConstantBuffer)command.Target;
                state.BindingsChanged = true;
                break;

            case CommandType.UpdateConstantBuffer:
                ((BackendConstantBuffer)command.Target).Update(Payload(in command));
                state.BindingsChanged = true;
                break;

            case CommandType.SetSampler:
                state.Samplers[command.A] = (GraphicsResource)command.Target;
                state.BindingsChanged = true;
                break;

            case CommandType.SetTexture:
                var texture = (ExplicitTextureView)command.Target;
                if (texture?.Samples == 1)
                {
                    _device.ThrowIfLost(texture);
                }

                state.Textures[command.A] = texture;
                state.BindingsChanged = true;
                break;

            case CommandType.SetStructuredBuffer:
                state.StructuredBuffers[command.A] = (ExplicitStructuredBuffer)command.Target;
                state.BindingsChanged = true;
                break;

            case CommandType.SetRenderTargets:
                _device.SetRenderTargets(
                    Array.ConvertAll((BackendTextureView[])command.Target, view => (ExplicitTextureView)view),
                    (ExplicitTextureView)command.Target2);
                break;

            case CommandType.ClearRenderTarget:
                _device.ClearColor((ExplicitTextureView)command.Target,
                    new Color4(command.X, command.Y, command.Z, command.W));
                break;

            case CommandType.ClearDepthStencil:
                _device.ClearDepth((ExplicitTextureView)command.Target, command.X, (byte)command.A);
                break;

            case CommandType.Forget:
                _device.Forget((ExplicitTextureView)command.Target);
                break;

            case CommandType.Draw:
                if (IsDrawable(command.A))
                {
                    _device.Draw(state, command.A, 1);
                }

                break;

            case CommandType.DrawInstanced:
                if (IsDrawable(Math.Min(command.A, command.B)))
                {
                    _device.Draw(state, command.A, command.B);
                }

                break;

            case CommandType.DrawIndexed:
                if (IsDrawable(command.A))
                {
                    CheckBuffer(state.IndexBuffer, "an index buffer");
                    _device.DrawIndexed(state, command.A, command.B, command.C);
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.Type, null);
        }
    }

    private bool IsDrawable(int count)
    {
        var state = _state;

        if (state.Pipeline == null)
        {
            throw new EngineApiException(_device.BackendName,
                $"pass '{state.PassName}': a draw was recorded without a pipeline");
        }

        state.Pipeline.CheckConstantBuffers(state.PassName, state.ConstantBuffers);

        if (state.Layout.Elements.Count > 0)
        {
            CheckBuffer(state.VertexBuffer, "a vertex buffer");
        }

        return count > 0 && state.Viewport is not { Width: <= 0 } and not { Height: <= 0 };
    }

    private void CheckBuffer(ExplicitBuffer buffer, string what)
    {
        if (buffer == null)
        {
            throw new EngineApiException(_device.BackendName,
                $"pass '{_state.PassName}': a draw needs {what}, but this list set none");
        }

        buffer.ThrowIfDisposed();

        if (buffer.Backing == null)
        {
            throw new EngineApiException(_device.BackendName,
                $"pass '{_state.PassName}': a draw needs {what}, but the one that is set is empty");
        }
    }
}
