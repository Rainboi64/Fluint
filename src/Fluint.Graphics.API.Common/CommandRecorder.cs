//
// CommandRecorder.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common;

public enum CommandType : byte
{
    Begin,
    End,
    SetPipeline,
    Draw,
    DrawInstanced,
    DrawIndexed,
    SetViewport,
    SetScissor,
    SetPrimitiveTopology,
    SetInputLayout,
    SetBlendState,
    SetDepthStencilState,
    SetRasterizerState,
    SetVertexBuffer,
    SetIndexBuffer,
    SetConstantBuffer,
    UpdateConstantBuffer,
    SetSampler,
    SetTexture,
    SetStructuredBuffer,
    SetRenderTargets,
    ClearRenderTarget,
    ClearDepthStencil,
    Forget
}

/// <summary>
///     One recorded call. It is a struct in a list, so recording a frame allocates nothing once the list has grown
///     to its working size. Which fields are used depends on <see cref="Type" />.
/// </summary>
public struct Command
{
    public CommandType Type;

    /// <summary>The resource, state object or pass name the command refers to.</summary>
    public object Target;

    /// <summary>The depth-stencil view of <see cref="CommandType.SetRenderTargets" />.</summary>
    public object Target2;

    /// <summary>Counts, offsets, slots and rectangles.</summary>
    public int A, B, C, D;

    /// <summary>Clear colour, or clear depth in <see cref="X" />.</summary>
    public float X, Y, Z, W;
}

/// <summary>
///     The recording half of a command list, shared by every backend. The interface methods only append to a list;
///     none of them talks to a graphics API. A backend supplies the other half, <see cref="Replay" />.
///     <para>
///         A replay starts with nothing bound. A list has to set the pipeline, buffers and textures it draws with
///         itself, and may not rely on what an earlier list left behind. The one thing that does carry over is the
///         render target.
///     </para>
/// </summary>
public abstract class CommandRecorder : ICommandList
{
    public const int MaxConstantBufferSlots = 16;
    public const int MaxTextureSlots = 16;

    private readonly List<Command> _commands = [];
    private readonly GraphicsDeviceBase _device;

    // Values copied by UpdateConstantBuffer live here, back to back; the command remembers offset and length.
    private byte[] _payload = new byte[512];
    private int _payloadSize;

    protected CommandRecorder(GraphicsDeviceBase device)
    {
        _device = device;
    }

    public void Submit()
    {
        Replay(CollectionsMarshal.AsSpan(_commands));
    }

    protected abstract void Replay(ReadOnlySpan<Command> commands);

    protected ReadOnlySpan<byte> Payload(in Command command)
    {
        return _payload.AsSpan(command.A, command.B);
    }

    public void Clear()
    {
        _commands.Clear();
        _payloadSize = 0;
    }

    public void Begin(string passName, IPipeline pipeline)
    {
        _commands.Add(new Command { Type = CommandType.Begin, Target = passName });

        if (pipeline == null)
        {
            return;
        }

        _commands.Add(new Command
        {
            Type = CommandType.SetPipeline,
            Target = Own<BackendPipeline>(pipeline, nameof(pipeline))
        });

        // "is not null" on purpose: Viewport overloads the != operator, and that overload dereferences its left
        // operand.
        if (pipeline.Viewport is not null)
        {
            SetViewport(pipeline.Viewport);
        }
    }

    public void End()
    {
        _commands.Add(new Command { Type = CommandType.End });
    }

    public void ClearRenderTarget(TextureView renderTarget, Color4 clearColor)
    {
        _commands.Add(new Command
        {
            Type = CommandType.ClearRenderTarget,
            Target = OwnView(renderTarget, nameof(renderTarget)),
            X = clearColor.Red,
            Y = clearColor.Green,
            Z = clearColor.Blue,
            W = clearColor.Alpha
        });
    }

    public void ClearDepthStencil(TextureView depthStencil, float clearDepth, byte clearStencil)
    {
        _commands.Add(new Command
        {
            Type = CommandType.ClearDepthStencil,
            Target = OwnView(depthStencil, nameof(depthStencil)),
            X = clearDepth,
            A = clearStencil
        });
    }

    public void Forget(TextureView target)
    {
        _commands.Add(new Command { Type = CommandType.Forget, Target = OwnView(target, nameof(target)) });
    }

    public void Draw(int vertexCount)
    {
        _commands.Add(new Command { Type = CommandType.Draw, A = vertexCount });
    }

    public void DrawInstanced(int vertexCount, int instanceCount)
    {
        _commands.Add(new Command { Type = CommandType.DrawInstanced, A = vertexCount, B = instanceCount });
    }

    public void DrawIndexed(int indexCount, int indexOffset, int vertexOffset)
    {
        _commands.Add(new Command
        {
            Type = CommandType.DrawIndexed,
            A = indexCount,
            B = indexOffset,
            C = vertexOffset
        });
    }

    public void SetBlendState(IBlendState blendState)
    {
        _commands.Add(new Command { Type = CommandType.SetBlendState, Target = BlendState.From(blendState) });
    }

    public void SetDepthStencilState(IDepthStencilState depthStencilState)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetDepthStencilState,
            Target = DepthStencilState.From(depthStencilState)
        });
    }

    public void SetRasterizerState(IRasterizerState rasterizerState)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetRasterizerState,
            Target = RasterizerState.From(rasterizerState)
        });
    }

    public void SetConstantBuffer(IConstantBuffer buffer, int slot, BufferScope bufferScope = BufferScope.Global)
    {
        CheckSlot(slot, MaxConstantBufferSlots);

        // Every backend so far makes a constant buffer visible to both stages, so bufferScope selects nothing.
        _commands.Add(new Command
        {
            Type = CommandType.SetConstantBuffer,
            Target = Own<BackendConstantBuffer>(buffer, nameof(buffer)),
            A = slot
        });
    }

    public unsafe void UpdateConstantBuffer<T>(IConstantBuffer buffer, in T constants) where T : unmanaged
    {
        var target = Own<BackendConstantBuffer>(buffer, nameof(buffer));
        var bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in constants));

        if (bytes.Length > target.SizeInBytes)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is {bytes.Length} bytes but the constant buffer holds {target.SizeInBytes}.",
                nameof(constants));
        }

        // The copy is the point: the caller's value may change or go away before Submit runs.
        if (_payloadSize + bytes.Length > _payload.Length)
        {
            Array.Resize(ref _payload, Math.Max(_payload.Length * 2, _payloadSize + bytes.Length));
        }

        bytes.CopyTo(_payload.AsSpan(_payloadSize));

        _commands.Add(new Command
        {
            Type = CommandType.UpdateConstantBuffer,
            Target = target,
            A = _payloadSize,
            B = bytes.Length
        });

        _payloadSize += bytes.Length;
    }

    public void SetIndexBuffer(IIndexBuffer indexBuffer)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetIndexBuffer,
            Target = Own<GraphicsResource>(indexBuffer, nameof(indexBuffer))
        });
    }

    public void SetInputLayout(IInputLayout inputLayout)
    {
        ArgumentNullException.ThrowIfNull(inputLayout);
        _commands.Add(new Command { Type = CommandType.SetInputLayout, Target = inputLayout });
    }

    public void SetPrimitiveTopology(PrimitiveTopology primitiveTopology)
    {
        _commands.Add(new Command { Type = CommandType.SetPrimitiveTopology, A = (int)primitiveTopology });
    }

    public void SetRenderTarget(TextureView renderTarget, TextureView depthStencilView)
    {
        SetRenderTargets(renderTarget == null ? [] : [renderTarget], depthStencilView);
    }

    public void SetRenderTargets(TextureView[] renderTargets, TextureView depthStencilView)
    {
        renderTargets ??= [];

        // A private copy, so the caller can reuse its array.
        var colors = new BackendTextureView[renderTargets.Length];
        for (var i = 0; i < colors.Length; i++)
        {
            colors[i] = OwnView(renderTargets[i], nameof(renderTargets)) ??
                        throw new ArgumentNullException(nameof(renderTargets), "A render target is null.");
        }

        _commands.Add(new Command
        {
            Type = CommandType.SetRenderTargets,
            Target = colors,
            Target2 = OwnView(depthStencilView, nameof(depthStencilView))
        });
    }

    public void SetSampler(ISampler sampler, int slot)
    {
        CheckSlot(slot, MaxTextureSlots);

        _commands.Add(new Command
        {
            Type = CommandType.SetSampler,
            Target = sampler == null ? null : Own<GraphicsResource>(sampler, nameof(sampler)),
            A = slot
        });
    }

    public void SetScissorRectangle(Rectangle rectangle)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetScissor,
            A = rectangle.X,
            B = rectangle.Y,
            C = rectangle.Width,
            D = rectangle.Height
        });
    }

    public void SetTexture(TextureView textureView, int slot)
    {
        CheckSlot(slot, MaxTextureSlots);

        _commands.Add(new Command
        {
            Type = CommandType.SetTexture,
            Target = OwnView(textureView, nameof(textureView)),
            A = slot
        });
    }

    public void SetStructuredBuffer(IStructuredBuffer buffer, int slot)
    {
        CheckSlot(slot, MaxTextureSlots);

        _commands.Add(new Command
        {
            Type = CommandType.SetStructuredBuffer,
            Target = Own<GraphicsResource>(buffer, nameof(buffer)),
            A = slot
        });
    }

    public void SetVertexBuffer(IVertexBuffer vertexBuffer)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetVertexBuffer,
            Target = Own<GraphicsResource>(vertexBuffer, nameof(vertexBuffer))
        });
    }

    public void SetViewport(Viewport viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);

        // Viewport is a class that its owner keeps changing; the numbers are copied so the recording holds the
        // value it had when the pass was recorded.
        _commands.Add(new Command
        {
            Type = CommandType.SetViewport,
            A = viewport.X,
            B = viewport.Y,
            C = viewport.Width,
            D = viewport.Height
        });
    }

    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var command in _commands)
        {
            text.Append(command.Type);
            if (command.Target != null)
            {
                text.Append(' ').Append(command.Target as string ?? command.Target.GetType().Name);
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    private static void CheckSlot(int slot, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, count);
    }

    /// <summary>
    ///     Checks at record time that a resource belongs to this device, so a mistake is reported where it was made
    ///     and not later, in the middle of a replay.
    /// </summary>
    private T Own<T>(object resource, string parameterName) where T : GraphicsResource
    {
        ArgumentNullException.ThrowIfNull(resource, parameterName);

        return resource is T own && ReferenceEquals(own.Device, _device)
            ? own
            : throw new ArgumentException(
                $"{resource.GetType().Name} was not created by the {_device.BackendName} device.", parameterName);
    }

    private BackendTextureView OwnView(TextureView view, string parameterName)
    {
        return view switch
        {
            null => null,
            BackendTextureView own when ReferenceEquals(own.Device, _device) => own,
            _ => throw new ArgumentException(
                $"The texture view was not created by the {_device.BackendName} device.", parameterName)
        };
    }
}
