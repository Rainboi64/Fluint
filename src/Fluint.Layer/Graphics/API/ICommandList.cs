//
// ICommandList.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     A deferred command list: every call below only records what should happen. Nothing reaches the GPU until
///     <see cref="Submit" /> replays the recording in order.
///     <para>
///         The consequence to keep in mind is that anything done outside the list happens "now", while everything
///         inside it happens "later". Data a draw depends on must therefore travel inside the list too. That is what
///         <see cref="UpdateConstantBuffer{T}" /> is for: it copies the value into the recording, so two draws in
///         one list can use the same buffer with different contents.
///     </para>
///     <para>
///         Rectangles (<see cref="SetViewport" />, <see cref="SetScissorRectangle" />) have their origin in the top
///         left corner of the current render target, whatever the underlying API uses.
///     </para>
/// </summary>
public interface ICommandList
{
    /// <summary>
    ///     Throws away the recording so the list can be recorded again.
    /// </summary>
    void Clear();

    /// <summary>
    ///     Starts a pass. With a pipeline it applies all of that pipeline's state (shaders, input layout, blend,
    ///     depth-stencil, rasterizer, viewport, topology), so a pass never inherits state from whatever drew before
    ///     it. A null pipeline only names the pass, for clears and render target changes.
    /// </summary>
    void Begin(string passName, IPipeline pipeline);

    void End();

    /// <summary>
    ///     Fills a colour target. Ignores scissor and blend state; does not touch depth.
    /// </summary>
    void ClearRenderTarget(TextureView renderTarget, Color4 clearColor);

    /// <summary>
    ///     Fills a depth-stencil target. Ignores scissor and depth-write state.
    /// </summary>
    void ClearDepthStencil(TextureView depthStencil, float clearDepth, byte clearStencil);

    /// <summary>
    ///     Says of one of the current targets that nobody needs it any more once drawing into them has ended. Then it is not written to memory, which
    ///     saves the most where every pixel has several samples: of those only the average stays. Of anything else nothing does, so it has to
    ///     be cleared before it is used again. Without effect for what is no current target.
    /// </summary>
    void Forget(TextureView target);

    void Draw(int vertexCount);

    /// <summary>
    ///     Draws the same <paramref name="vertexCount" /> vertices <paramref name="instanceCount" /> times. The
    ///     vertex shader sees which time it is in <c>INSTANCE_ID</c>, counted from 0, and usually reads from a
    ///     structured buffer what is different about it, such as its place and colour.
    /// </summary>
    void DrawInstanced(int vertexCount, int instanceCount);

    /// <summary>
    ///     Draws <paramref name="indexCount" /> indices starting at index <paramref name="indexOffset" />;
    ///     <paramref name="vertexOffset" /> is added to every index before it is used to fetch a vertex.
    /// </summary>
    void DrawIndexed(int indexCount, int indexOffset, int vertexOffset);

    /// <summary>
    ///     Overrides the pipeline's blend state for the rest of the pass. Null selects the default (blending off).
    /// </summary>
    void SetBlendState(IBlendState blendState);

    /// <summary>
    ///     Overrides the pipeline's depth-stencil state for the rest of the pass. Null selects the default
    ///     (depth test and write on, less-or-equal).
    /// </summary>
    void SetDepthStencilState(IDepthStencilState depthStencilState);

    /// <summary>
    ///     Overrides the pipeline's rasterizer state for the rest of the pass. Null selects the default
    ///     (solid, no culling).
    /// </summary>
    void SetRasterizerState(IRasterizerState rasterizerState);

    /// <summary>
    ///     Binds a constant buffer to <paramref name="slot" />, the number the shader declares for the block.
    /// </summary>
    void SetConstantBuffer(IConstantBuffer buffer, int slot, BufferScope bufferScope = BufferScope.Global);

    /// <summary>
    ///     Records new contents for a constant buffer. The value is copied now and written to the buffer when the
    ///     replay reaches this point, so it applies to the draws recorded after it and not to the ones before.
    /// </summary>
    void UpdateConstantBuffer<T>(IConstantBuffer buffer, in T constants) where T : unmanaged;

    void SetIndexBuffer(IIndexBuffer indexBuffer);
    void SetInputLayout(IInputLayout inputLayout);
    void SetPrimitiveTopology(PrimitiveTopology primitiveTopology);

    /// <summary>
    ///     Directs the following draws and clears at one colour target. Passing null for both selects the window's
    ///     own back buffer.
    /// </summary>
    void SetRenderTarget(TextureView renderTarget, TextureView depthStencilView);

    void SetRenderTargets(TextureView[] renderTargets, TextureView depthStencilView);
    void SetSampler(ISampler sampler, int slot);
    void SetScissorRectangle(Rectangle rectangle);
    void SetTexture(TextureView textureView, int slot);
    void SetStructuredBuffer(IStructuredBuffer buffer, int slot);
    void SetVertexBuffer(IVertexBuffer vertexBuffer);
    void SetViewport(Viewport viewport);

    /// <summary>
    ///     Replays the recording on the device. The recording is kept, so the same list can be submitted again.
    /// </summary>
    void Submit();
}
