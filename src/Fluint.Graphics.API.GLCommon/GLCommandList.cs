//
// GLCommandList.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Records commands and later replays them as OpenGL calls.
///     <para>
///         The class has two halves that never run at the same time. The interface methods (the first half of the
///         file) only append to <see cref="_commands" />: they make no OpenGL call and can therefore be used before
///         anything is drawn. <see cref="Submit" /> (the second half) walks the recording and is the only place
///         that talks to the driver.
///     </para>
///     <para>
///         A replay starts with nothing bound. A list has to set the pipeline, buffers and textures it draws with
///         itself, and may not rely on what an earlier list left behind. The one thing that does carry over is the
///         render target.
///     </para>
/// </summary>
public sealed class GLCommandList : ICommandList
{
    private const int MaxConstantBufferSlots = 16;

    private enum CommandType : byte
    {
        Begin,
        End,
        SetPipeline,
        Draw,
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
        ClearDepthStencil
    }

    /// <summary>
    ///     One recorded call. It is a struct in a list, so recording a frame allocates nothing once the list has
    ///     grown to its working size. Which fields are used depends on <see cref="Type" />.
    /// </summary>
    private struct Command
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

    private readonly List<Command> _commands = [];
    private readonly GLDevice _device;

    // Values copied by UpdateConstantBuffer live here, back to back; the command remembers offset and length.
    private byte[] _payload = new byte[512];
    private int _payloadSize;

    public GLCommandList(GLDevice device)
    {
        _device = device;
    }

    #region Recording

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

        _commands.Add(new Command { Type = CommandType.SetPipeline, Target = GLPipeline.From(pipeline) });

        // "is not null" on purpose: Viewport overloads the != operator, and that overload dereferences its
        // left operand.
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
            Target = GLTextureView.From(renderTarget, nameof(renderTarget)),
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
            Target = GLTextureView.From(depthStencil, nameof(depthStencil)),
            X = clearDepth,
            A = clearStencil
        });
    }

    public void Draw(int vertexCount)
    {
        _commands.Add(new Command { Type = CommandType.Draw, A = vertexCount });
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
        _commands.Add(new Command { Type = CommandType.SetBlendState, Target = GLBlendState.From(blendState) });
    }

    public void SetDepthStencilState(IDepthStencilState depthStencilState)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetDepthStencilState,
            Target = GLDepthStencilState.From(depthStencilState)
        });
    }

    public void SetRasterizerState(IRasterizerState rasterizerState)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetRasterizerState,
            Target = GLRasterizerState.From(rasterizerState)
        });
    }

    public void SetConstantBuffer(IConstantBuffer buffer, int slot, BufferScope bufferScope = BufferScope.Global)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, MaxConstantBufferSlots);

        // OpenGL binds a uniform buffer for the whole program, so bufferScope has nothing to select here.
        _commands.Add(new Command
        {
            Type = CommandType.SetConstantBuffer,
            Target = Own<GLConstantBuffer>(buffer, nameof(buffer)),
            A = slot
        });
    }

    public void UpdateConstantBuffer<T>(IConstantBuffer buffer, in T constants) where T : unmanaged
    {
        var target = Own<GLConstantBuffer>(buffer, nameof(buffer));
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
            Target = Own<GLIndexBuffer>(indexBuffer, nameof(indexBuffer))
        });
    }

    public void SetInputLayout(IInputLayout inputLayout)
    {
        _commands.Add(new Command { Type = CommandType.SetInputLayout, Target = GLInputLayout.From(inputLayout) });
    }

    public void SetPrimitiveTopology(PrimitiveTopology primitiveTopology)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetPrimitiveTopology,
            A = (int)primitiveTopology.ToOpenTK()
        });
    }

    public void SetRenderTarget(TextureView renderTarget, TextureView depthStencilView)
    {
        SetRenderTargets(renderTarget == null ? [] : [renderTarget], depthStencilView);
    }

    public void SetRenderTargets(TextureView[] renderTargets, TextureView depthStencilView)
    {
        renderTargets ??= [];

        // A private copy, so the caller can reuse its array.
        var colors = new GLTextureView[renderTargets.Length];
        for (var i = 0; i < colors.Length; i++)
        {
            colors[i] = GLTextureView.From(renderTargets[i], nameof(renderTargets)) ??
                        throw new ArgumentNullException(nameof(renderTargets), "A render target is null.");
        }

        _commands.Add(new Command
        {
            Type = CommandType.SetRenderTargets,
            Target = colors,
            Target2 = GLTextureView.From(depthStencilView, nameof(depthStencilView))
        });
    }

    public void SetSampler(ISampler sampler, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);

        _commands.Add(new Command
        {
            Type = CommandType.SetSampler,
            Target = sampler == null ? null : Own<GLSampler>(sampler, nameof(sampler)),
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
        ArgumentOutOfRangeException.ThrowIfNegative(slot);

        _commands.Add(new Command
        {
            Type = CommandType.SetTexture,
            Target = GLTextureView.From(textureView, nameof(textureView)),
            A = slot
        });
    }

    public void SetStructuredBuffer(IStructuredBuffer buffer, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);

        _commands.Add(new Command
        {
            Type = CommandType.SetStructuredBuffer,
            Target = Own<GLStructuredBuffer>(buffer, nameof(buffer)),
            A = slot
        });
    }

    public void SetVertexBuffer(IVertexBuffer vertexBuffer)
    {
        _commands.Add(new Command
        {
            Type = CommandType.SetVertexBuffer,
            Target = Own<GLVertexBuffer>(vertexBuffer, nameof(vertexBuffer))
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
                text.Append(' ').Append(command.Target is string name ? name : command.Target.GetType().Name);
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    /// <summary>
    ///     Checks at record time that a resource belongs to this backend, so a mistake is reported where it was made
    ///     and not later, in the middle of a replay.
    /// </summary>
    private static T Own<T>(object resource, string parameterName) where T : GLResource
    {
        return resource as T ?? throw new ArgumentException(
            resource == null
                ? "A resource is required."
                : $"{resource.GetType().Name} was not created by the OpenGL backend.", parameterName);
    }

    #endregion

    #region Replay

    // What the replay has bound so far. OpenGL could be asked for most of this, but asking is slow and the list
    // already knows, because it made the calls.
    private readonly GLConstantBuffer[] _constantBuffers = new GLConstantBuffer[MaxConstantBufferSlots];
    private GLDepthStencilState _depthStencil;
    private GLIndexBuffer _indexBuffer;
    private GLInputLayout _layout;
    private string _passName;
    private GLPipeline _pipeline;
    private PrimitiveType _primitiveType;
    private GLRasterizerState _rasterizer;

    public void Submit()
    {
        _device.DiscardStaleErrors();

        Array.Clear(_constantBuffers);
        _depthStencil = null;
        _indexBuffer = null;
        _layout = null;
        _passName = null;
        _pipeline = null;
        _primitiveType = PrimitiveType.Triangles;
        _rasterizer = null;

        var commands = CollectionsMarshal.AsSpan(_commands);

        for (var i = 0; i < commands.Length; i++)
        {
            ref readonly var command = ref commands[i];
            Execute(in command);

            if (_device.ValidateEveryCommand)
            {
                _device.ThrowOnError($"pass '{_passName}', command {i} ({command.Type})");
            }
        }

        _device.ThrowOnError($"pass '{_passName}'");
    }

    private void Execute(in Command command)
    {
        switch (command.Type)
        {
            case CommandType.Begin:
                _passName = (string)command.Target;
                break;

            case CommandType.End:
                // One check per pass keeps the cost negligible and still names the pass that went wrong.
                _device.ThrowOnError($"pass '{_passName}'");
                break;

            case CommandType.SetPipeline:
                _pipeline = Alive((GLPipeline)command.Target);
                GL.UseProgram(_pipeline.Program);

                // All of it, every time: whatever the previous pass or the UI renderer left behind is replaced.
                _pipeline.Blend.Apply();
                ApplyDepthStencil(_pipeline.DepthStencil);
                ApplyRasterizer(_pipeline.Rasterizer);
                BindLayout(_pipeline.Layout);
                _primitiveType = _pipeline.PrimitiveTopology.ToOpenTK();
                break;

            case CommandType.SetViewport:
                GL.Viewport(command.A, FlipY(command.B, command.D), command.C, command.D);
                break;

            case CommandType.SetScissor:
                GL.Scissor(command.A, FlipY(command.B, command.D), command.C, command.D);
                break;

            case CommandType.SetPrimitiveTopology:
                _primitiveType = (PrimitiveType)command.A;
                break;

            case CommandType.SetInputLayout:
                BindLayout((GLInputLayout)command.Target);
                break;

            case CommandType.SetBlendState:
                ((GLBlendState)command.Target).Apply();
                break;

            case CommandType.SetDepthStencilState:
                ApplyDepthStencil((GLDepthStencilState)command.Target);
                break;

            case CommandType.SetRasterizerState:
                ApplyRasterizer((GLRasterizerState)command.Target);
                break;

            case CommandType.SetVertexBuffer:
            {
                var buffer = Alive((GLVertexBuffer)command.Target);
                var layout = RequireLayout();
                _device.VertexArrayVertexBuffer(layout.Handle, layout.Attributes, buffer.Handle,
                    buffer.VertexStride);
                break;
            }

            case CommandType.SetIndexBuffer:
                _indexBuffer = Alive((GLIndexBuffer)command.Target);
                _device.VertexArrayIndexBuffer(RequireLayout().Handle, _indexBuffer.Handle);
                break;

            case CommandType.SetConstantBuffer:
            {
                var buffer = Alive((GLConstantBuffer)command.Target);
                GL.BindBufferBase(BufferRangeTarget.UniformBuffer, command.A, buffer.Handle);
                _constantBuffers[command.A] = buffer;
                break;
            }

            case CommandType.UpdateConstantBuffer:
                Alive((GLConstantBuffer)command.Target).Update(_payload.AsSpan(command.A, command.B));
                break;

            case CommandType.SetSampler:
                GL.BindSampler(command.A, command.Target == null ? 0 : Alive((GLSampler)command.Target).Handle);
                break;

            case CommandType.SetTexture:
            {
                var view = (GLTextureView)command.Target;
                view?.ThrowIfDisposed();
                _device.BindTextureUnit(command.A, TextureTarget.Texture2D, view?.Name ?? 0);
                break;
            }

            case CommandType.SetStructuredBuffer:
                _device.BindTextureUnit(command.A, TextureTarget.TextureBuffer,
                    Alive((GLStructuredBuffer)command.Target).Texture);
                break;

            case CommandType.SetRenderTargets:
                _device.SetRenderTargets((GLTextureView[])command.Target, (GLTextureView)command.Target2);
                break;

            case CommandType.ClearRenderTarget:
                ClearColor(in command);
                break;

            case CommandType.ClearDepthStencil:
                ClearDepth(in command);
                break;

            case CommandType.Draw:
                ValidateDraw();
                GL.DrawArrays(_primitiveType, 0, command.A);
                break;

            case CommandType.DrawIndexed:
            {
                ValidateDraw();

                var indices = _indexBuffer ?? throw new EngineApiException(_device.BackendName,
                    $"pass '{_passName}': DrawIndexed without an index buffer");

                // OpenGL wants the start as a byte offset into the index buffer, so it depends on the index size.
                GL.DrawElementsBaseVertex(_primitiveType, command.A, indices.ElementType,
                    (IntPtr)((long)command.B * indices.IndexSize), command.C);
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.Type, null);
        }
    }

    private void ApplyDepthStencil(GLDepthStencilState state)
    {
        _depthStencil = state;
        state.Apply();
    }

    private void ApplyRasterizer(GLRasterizerState state)
    {
        _rasterizer = state;
        state.Apply();
    }

    private void BindLayout(GLInputLayout layout)
    {
        _layout = Alive(layout);
        _indexBuffer = null;
        GL.BindVertexArray(layout.Handle);
    }

    private GLInputLayout RequireLayout()
    {
        return _layout ?? throw new EngineApiException(_device.BackendName,
            $"pass '{_passName}': a buffer was set before any pipeline or input layout");
    }

    /// <summary>
    ///     Converts the top edge of a rectangle measured from the top of the render target into the bottom edge
    ///     measured from the bottom, which is what OpenGL expects.
    /// </summary>
    private int FlipY(int top, int height)
    {
        return _device.CurrentTargetHeight - (top + height);
    }

    private unsafe void ClearColor(in Command command)
    {
        var view = (GLTextureView)command.Target;
        view?.ThrowIfDisposed();

        // A view that is part of the current target is cleared in place. Any other view gets a framebuffer of
        // its own for the duration of the clear.
        var index = view == null ? 0 : Array.IndexOf(_device.CurrentColorTargets, view);
        var current = _device.CurrentFramebuffer;

        if (index < 0)
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _device.GetFramebuffer([view], null));
            index = 0;
        }

        // An OpenGL clear obeys the scissor rectangle and the write masks; the contract says it does not.
        GL.Disable(EnableCap.ScissorTest);
        GL.ColorMask(true, true, true, true);

        var color = stackalloc float[4] { command.X, command.Y, command.Z, command.W };
        GL.ClearBuffer(ClearBuffer.Color, index, color);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, current);
        RestoreAfterClear();
    }

    private void ClearDepth(in Command command)
    {
        var view = (GLTextureView)command.Target;
        view?.ThrowIfDisposed();

        var current = _device.CurrentFramebuffer;

        if (view != null && !ReferenceEquals(view, _device.CurrentDepthTarget))
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _device.GetFramebuffer([], view));
        }

        // Setting the clear values does not clear anything; glClear does. And with depth writes masked off it
        // would silently do nothing, so the masks are opened first.
        GL.Disable(EnableCap.ScissorTest);
        GL.DepthMask(true);
        GL.StencilMask(-1);
        // The cast matters: with a float argument the binding picks glClearDepthf, which is OpenGL 4.1.
        GL.ClearDepth((double)command.X);
        GL.ClearStencil(command.A);
        GL.Clear(ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, current);
        RestoreAfterClear();
    }

    /// <summary>
    ///     Puts back the switches a clear had to change, if this replay has set them. If it has not, the next pass
    ///     sets them anyway.
    /// </summary>
    private void RestoreAfterClear()
    {
        if (_rasterizer is { IsScissorEnabled: true })
        {
            GL.Enable(EnableCap.ScissorTest);
        }

        if (_depthStencil != null)
        {
            GL.DepthMask(_depthStencil.IsDepthWriteEnabled);
        }
    }

    /// <summary>
    ///     Catches the mistakes OpenGL answers with undefined behaviour instead of an error: drawing without a
    ///     pipeline, and a constant buffer that is missing or smaller than the block the shader reads.
    /// </summary>
    private void ValidateDraw()
    {
        if (_pipeline == null)
        {
            throw new EngineApiException(_device.BackendName,
                $"pass '{_passName}': a draw was recorded without a pipeline");
        }

        foreach (var block in _pipeline.UniformBlocks)
        {
            var buffer = block.Slot < MaxConstantBufferSlots ? _constantBuffers[block.Slot] : null;

            if (buffer == null)
            {
                throw new EngineApiException(_device.BackendName,
                    $"pass '{_passName}': shader block '{block.Name}' reads constant buffer slot {block.Slot}, but this list bound nothing there");
            }

            if (buffer.SizeInBytes < block.SizeInBytes)
            {
                throw new EngineApiException(_device.BackendName,
                    $"pass '{_passName}': shader block '{block.Name}' reads {block.SizeInBytes} bytes from slot {block.Slot}, but the constant buffer bound there holds only {buffer.SizeInBytes}");
            }
        }
    }

    private static T Alive<T>(T resource) where T : GLResource
    {
        resource.ThrowIfDisposed();
        return resource;
    }

    #endregion
}
