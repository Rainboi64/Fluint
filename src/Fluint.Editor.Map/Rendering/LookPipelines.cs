//
// LookPipelines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The same way of drawing for blocks by hand, and for the boxes and all other parts of copies and living things.</summary>
internal readonly record struct PipelineSet(IPipeline Hand, IPipeline Boxes, IPipeline Others);

/// <summary>What the passes of looks are drawn with. Each text is compiled once, when it is needed for the first time.</summary>
internal sealed class LookPipelines(IGraphicsFactory factory) : IDisposable
{
    /// <summary>Multiplies what is there with the alpha of the shader. Only the editor itself does that.</summary>
    public const LookBlend Weaken = (LookBlend)(-1);

    private readonly Dictionary<(string Pixel, LookBlend Blend, LookDepth Depth, LookFaces Which, bool IsFinished), (PipelineSet Set, Shader Pixel)> _sets = [];
    private readonly Dictionary<object, IDisposable> _shared = [];

    /// <summary>How many different passes there are. For tests.</summary>
    public int Count => _sets.Count;

    /// <summary>The pipelines for a pass. Throws when its shader does not compile.</summary>
    /// <param name="pass">What to draw.</param>
    /// <param name="isFinished">Whether for a finished picture, without marks.</param>
    public PipelineSet Of(LookPass pass, bool isFinished)
    {
        var depth = pass switch { FacePass faces => faces.Test, LinePass lines => lines.Test, _ => LookDepth.Any };
        var which = (pass as FacePass)?.Which ?? LookFaces.All;
        var text = LookShaders.PixelOf(pass);
        isFinished &= pass is not ScreenPass;
        if (_sets.TryGetValue((text, pass.Blend, depth, which, isFinished), out var known))
        {
            return known.Set;
        }

        var pixel = factory.CreateShader(ShaderStage.Pixel, text, pass is FacePass ? VertexType.PositionTextureNormalTangent : VertexType.Unknown, []);
        try
        {
            var set = pass switch
            {
                FacePass { WithImages: var withImages } => new PipelineSet(
                    Faces(LookShaders.FaceVertex(which, withImages, isFinished) + LookShaders.HandFaceVertex, VertexType.PositionTextureNormalTangent),
                    Faces(LookShaders.FaceVertex(which, withImages, isFinished) + MapShaders.BoxFaceVertex, VertexType.Unknown),
                    Faces(LookShaders.FaceVertex(which, withImages, isFinished) + MapShaders.TriangleFaceVertex, VertexType.Unknown)),
                LinePass => new PipelineSet(Flat(LookShaders.LookVertex(isFinished) + MapShaders.LineVertex), Flat(LookShaders.LookVertex(isFinished) + MapShaders.BoxLineVertex),
                    Flat(LookShaders.LookVertex(isFinished) + MapShaders.EdgeLineVertex)),
                _ => new PipelineSet(Flat(LookShaders.ScreenVertex), null!, null!)
            };
            _sets.Add((text, pass.Blend, depth, which, isFinished), (set, pixel));
            return set;
        }
        catch
        {
            pixel.Dispose();
            throw;
        }

        IPipeline Faces(string vertex, VertexType type)
        {
            return Create(vertex, type, CullMode.Back);
        }

        IPipeline Flat(string vertex)
        {
            return Create(vertex, VertexType.Unknown, CullMode.None);
        }

        IPipeline Create(string vertex, VertexType type, CullMode cull)
        {
            var stage = Shared(vertex, () => factory.CreateShader(ShaderStage.Vertex, vertex, type, []));
            return factory.CreatePipeline(stage, pixel, stage.InputLayout, BlendOf(pass.Blend), DepthOf(depth),
                Shared(cull, () => factory.CreateRasterizerState(cull, FillMode.Solid, true, false, false, false)), new Viewport(0, 0, 1, 1), PrimitiveTopology.TriangleList);
        }
    }

    /// <summary>Forgets all passes, because looks have come or gone. What is still needed is compiled again.</summary>
    public void Clear()
    {
        foreach (var (set, pixel) in _sets.Values)
        {
            foreach (var pipeline in (IPipeline?[])[set.Hand, set.Boxes, set.Others])
            {
                pipeline?.Dispose();
            }

            pixel.Dispose();
        }

        _sets.Clear();
    }

    public void Dispose()
    {
        Clear();
        foreach (var shared in _shared.Values)
        {
            shared.Dispose();
        }

        _shared.Clear();
    }

    private IBlendState BlendOf(LookBlend blend)
    {
        return Shared(blend, () => blend switch
        {
            // The pictures are laid over the panel, so their own opacity has to come out right as well.
            LookBlend.Mix => factory.CreateBlendState(true, Blend.SourceAlpha, Blend.InverseSourceAlpha, BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add),
            LookBlend.Most => factory.CreateBlendState(true, Blend.One, Blend.One, BlendOperation.Max, Blend.One, Blend.One, BlendOperation.Max),
            LookBlend.Add => factory.CreateBlendState(true, Blend.One, Blend.One, BlendOperation.Add, Blend.One, Blend.One, BlendOperation.Add),
            LookBlend.Over => factory.CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add),
            Weaken => factory.CreateBlendState(true, Blend.Zero, Blend.SourceAlpha, BlendOperation.Add, Blend.Zero, Blend.SourceAlpha, BlendOperation.Add),
            _ => factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add)
        });
    }

    private IDepthStencilState DepthOf(LookDepth depth)
    {
        return Shared(depth, () => depth switch
        {
            LookDepth.Solid => factory.CreateDepthStencilState(true, true, ComparisonFunction.LessEqual),
            LookDepth.InFront => factory.CreateDepthStencilState(true, false, ComparisonFunction.LessEqual),
            LookDepth.Behind => factory.CreateDepthStencilState(true, false, ComparisonFunction.Greater),
            _ => factory.CreateDepthStencilState(false, false, ComparisonFunction.Always)
        });
    }

    private T Shared<T>(object key, Func<T> create) where T : IDisposable
    {
        if (!_shared.TryGetValue(key, out var shared))
        {
            _shared.Add(key, shared = create());
        }

        return (T)shared;
    }
}
