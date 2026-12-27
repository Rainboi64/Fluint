//
// GLCommandList.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Replays recorded commands as OpenGL calls, one after the other. OpenGL itself works like that, so there is
///     little to translate.
/// </summary>
public sealed class GLCommandList : CommandRecorder
{
    private readonly GLDevice _device;

    public GLCommandList(GLDevice device) : base(device)
    {
        _device = device;
    }

    // What the replay has bound so far. OpenGL could be asked for most of this, but asking is slow and the list
    // already knows, because it made the calls.
    private readonly BackendConstantBuffer[] _constantBuffers = new BackendConstantBuffer[MaxConstantBufferSlots];
    private DepthStencilState _depthStencil;
    private GLIndexBuffer _indexBuffer;
    private GLInputLayout _layout;
    private string _passName;
    private GLPipeline _pipeline;
    private PrimitiveType _primitiveType;
    private RasterizerState _rasterizer;

    // Both are counted from the top, OpenGL counts from the bottom. So where they are depends on how high the target is.
    private (int X, int Y, int Width, int Height)? _scissor, _viewport;

    protected override void Replay(ReadOnlySpan<Command> commands)
    {
        if (_device.ChecksEveryPass)
        {
            _device.DiscardStaleErrors();
        }

        Array.Clear(_constantBuffers);
        _depthStencil = null;
        _indexBuffer = null;
        _layout = null;
        _passName = null;
        _pipeline = null;
        _primitiveType = PrimitiveType.Triangles;
        _rasterizer = null;
        _scissor = _viewport = null;

        for (var i = 0; i < commands.Length; i++)
        {
            ref readonly var command = ref commands[i];
            Execute(in command);

            if (_device.ValidateEveryCommand)
            {
                _device.ThrowOnError($"pass '{_passName}', command {i} ({command.Type})");
            }
        }

        CheckPass();
    }

    private void CheckPass()
    {
        if (_device.ChecksEveryPass)
        {
            _device.ThrowOnError($"pass '{_passName}'");
        }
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
                CheckPass();
                break;

            case CommandType.SetPipeline:
                _pipeline = Alive((GLPipeline)command.Target);
                GL.UseProgram(_pipeline.Program);

                // All of it, every time: whatever the previous pass or the UI renderer left behind is replaced.
                GLState.Apply(_pipeline.Blend);
                ApplyDepthStencil(_pipeline.DepthStencil);
                ApplyRasterizer(_pipeline.Rasterizer);
                BindLayout(_pipeline.Layout);
                _primitiveType = _pipeline.PrimitiveTopology.ToOpenTK();
                break;

            case CommandType.SetViewport:
                _viewport = (command.A, command.B, command.C, command.D);
                ApplyViewport();
                break;

            case CommandType.SetScissor:
                _scissor = (command.A, command.B, command.C, command.D);
                ApplyScissor();
                break;

            case CommandType.SetPrimitiveTopology:
                _primitiveType = ((PrimitiveTopology)command.A).ToOpenTK();
                break;

            case CommandType.SetInputLayout:
                BindLayout(GLInputLayout.From((IInputLayout)command.Target));
                break;

            case CommandType.SetBlendState:
                GLState.Apply((BlendState)command.Target);
                break;

            case CommandType.SetDepthStencilState:
                ApplyDepthStencil((DepthStencilState)command.Target);
                break;

            case CommandType.SetRasterizerState:
                ApplyRasterizer((RasterizerState)command.Target);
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
                Alive((GLConstantBuffer)command.Target).Update(Payload(in command));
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
                Alive((GLStructuredBuffer)command.Target).Bind(command.A);
                break;

            case CommandType.SetRenderTargets:
                _device.SetRenderTargets(Array.ConvertAll((BackendTextureView[])command.Target, view => (GLTextureView)view), (GLTextureView)command.Target2);
                RestoreAfterClear();
                ApplyViewport();
                ApplyScissor();
                break;

            case CommandType.ClearRenderTarget:
                ClearColor(in command);
                break;

            case CommandType.Forget:
                break; // OpenGL 3.3 cannot be told.

            case CommandType.ClearDepthStencil:
                ClearDepth(in command);
                break;

            case CommandType.Draw:
                ValidateDraw();
                GL.DrawArrays(_primitiveType, 0, command.A);
                break;

            case CommandType.DrawInstanced:
                ValidateDraw();
                GL.DrawArraysInstanced(_primitiveType, 0, command.A, command.B);
                break;

            case CommandType.DrawIndexed:
            {
                ValidateDraw();

                var indices = _indexBuffer ?? throw new EngineApiException(_device.BackendName,
                    $"pass '{_passName}': DrawIndexed without an index buffer");

                // OpenGL wants the start as a byte offset into the index buffer, so it depends on the index size.
                _device.DrawElements(_primitiveType, command.A, indices.ElementType,
                    (IntPtr)((long)command.B * indices.IndexSize), command.C);
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.Type, null);
        }
    }

    private void ApplyViewport()
    {
        if (_viewport is { } viewport)
        {
            GL.Viewport(viewport.X, FlipY(viewport.Y, viewport.Height), viewport.Width, viewport.Height);
        }
    }

    private void ApplyScissor()
    {
        if (_scissor is { } scissor)
        {
            GL.Scissor(scissor.X, FlipY(scissor.Y, scissor.Height), scissor.Width, scissor.Height);
        }
    }

    private void ApplyDepthStencil(DepthStencilState state)
    {
        _depthStencil = state;
        GLState.Apply(state);
    }

    private void ApplyRasterizer(RasterizerState state)
    {
        _rasterizer = state;
        GLState.Apply(state, _device);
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
        if (view != null && Array.IndexOf(_device.CurrentColorTargets, view) < 0)
        {
            _device.Average(view);
        }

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
        _device.ClearDepthValue(command.X);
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

        _pipeline.CheckConstantBuffers(_passName, _constantBuffers);
    }

    private static T Alive<T>(T resource) where T : GraphicsResource
    {
        resource.ThrowIfDisposed();
        return resource;
    }

}
