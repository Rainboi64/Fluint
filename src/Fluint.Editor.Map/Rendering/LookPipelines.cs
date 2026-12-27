//
// LookPipelines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The same way of drawing for blocks by hand, and for the boxes and all other parts of copies.</summary>
internal readonly record struct PipelineSet(IPipeline Hand, IPipeline Boxes, IPipeline Others);

/// <summary>What the passes of looks are drawn with. Each text is compiled once, when it is needed for the first time.</summary>
/// <param name="factory">Makes them.</param>
/// <param name="isCut">Whether for views that are cut by a <see cref="ViewSection" />. Those have shaders of their own, so that all others do not pay for it.</param>
internal sealed class LookPipelines(IGraphicsFactory factory, bool isCut = false) : IDisposable
{
    /// <summary>Multiplies what is there with the alpha of the shader. Only the editor itself does that.</summary>
    public const LookBlend Weaken = (LookBlend)(-1);

    private readonly Dictionary<(string Pixel, LookBlend Blend, LookDepth Depth, LookFaces Which, bool IsFinished, bool IsGround), (PipelineSet Set, Shader Pixel)> _sets = [];
    private readonly Dictionary<object, IDisposable> _shared = [];
    private readonly Dictionary<(string Pass, LookBlend Blend, LookDepth Depth, LookFaces Which, bool IsFinished, string Script, bool IsGround), ScriptSet> _scripts = [];

    // The same as above for who asks in every frame: comparing the texts would cost more than drawing. Forgotten whenever something changes. A look makes its
    // passes anew for every frame, but not the texts in them.
    private readonly Dictionary<(ByReference Shader, ByReference Functions, LookBlend Blend, LookDepth Depth, LookFaces Which, bool IsFinished, ByReference Script, bool IsGround), ScriptSet> _found = [];
    private bool _isChanged;

    // Scripts that are compiled at the same time.
    private const int Workers = 2;

    /// <summary>How many different passes there are. For tests.</summary>
    public int Count => _sets.Count;

    /// <summary>The pipelines for a pass. Throws when its shader does not compile.</summary>
    /// <param name="pass">What to draw.</param>
    /// <param name="isFinished">Whether for a finished picture, without marks.</param>
    /// <param name="isGround">Whether for ground. Then only the first pipeline of the set is there.</param>
    public PipelineSet Of(LookPass pass, bool isFinished, bool isGround = false)
    {
        var depth = pass switch { FacePass faces => faces.Test, LinePass lines => lines.Test, _ => LookDepth.Any };
        var which = (pass as FacePass)?.Which ?? LookFaces.All;
        var text = LookShaders.PixelOf(pass, null, isCut);
        isFinished &= pass is not ScreenPass;
        if (_sets.TryGetValue((text, pass.Blend, depth, which, isFinished, isGround), out var known))
        {
            return known.Set;
        }

        var pixel = factory.CreateShader(ShaderStage.Pixel, text, pass is FacePass && !isGround ? VertexType.PositionTextureNormalTangent : VertexType.Unknown, []);
        try
        {
            var parts = PartsOf(pass, isFinished, isGround);
            var set = new PipelineSet(parts[0](pixel), parts.ElementAtOrDefault(1)?.Invoke(pixel)!, parts.ElementAtOrDefault(2)?.Invoke(pixel)!);
            _sets.Add((text, pass.Blend, depth, which, isFinished, isGround), (set, pixel));
            return set;
        }
        catch
        {
            pixel.Dispose();
            throw;
        }
    }

    // What makes the pipelines of a pass from its pixel shader. Everything else that they need is there already, so any thread can call them.
    private Func<Shader, IPipeline>[] PartsOf(LookPass pass, bool isFinished, bool isGround)
    {
        var depth = DepthOf(pass switch { FacePass faces => faces.Test, LinePass lines => lines.Test, _ => LookDepth.Any });
        var blend = BlendOf(pass.Blend);
        return pass switch
        {
            FacePass { WithImages: var withImages, Which: var which } when isGround => [Faces(LookShaders.FaceVertex(which, withImages, isFinished) + LookShaders.GroundVertex, VertexType.Unknown)],
            FacePass { WithImages: var withImages, Which: var which } =>
            [
                Faces(LookShaders.FaceVertex(which, withImages, isFinished) + LookShaders.HandFaceVertex, VertexType.PositionTextureNormalTangent),
                Faces(LookShaders.FaceVertex(which, withImages, isFinished) + MapShaders.BoxFaceVertex, VertexType.Unknown),
                Faces(LookShaders.FaceVertex(which, withImages, isFinished) + MapShaders.TriangleFaceVertex, VertexType.Unknown)
            ],
            LinePass =>
            [
                Flat(LookShaders.LookVertex(isFinished) + MapShaders.LineVertex), Flat(LookShaders.LookVertex(isFinished) + MapShaders.BoxLineVertex), Flat(LookShaders.LookVertex(isFinished) + MapShaders.EdgeLineVertex)
            ],
            _ => [Flat(LookShaders.ScreenVertex)]
        };

        Func<Shader, IPipeline> Faces(string vertex, VertexType type)
        {
            return Create((isCut ? MapShaders.Cut : "") + vertex, type, CullMode.Back);
        }

        Func<Shader, IPipeline> Flat(string vertex)
        {
            return Create((isCut && pass is LinePass ? MapShaders.Cut : "") + vertex, VertexType.Unknown, CullMode.None);
        }

        Func<Shader, IPipeline> Create(string vertex, VertexType type, CullMode cull)
        {
            var stage = Shared(vertex, () => factory.CreateShader(ShaderStage.Vertex, vertex, type, []));
            var sides = Shared(cull, () => factory.CreateRasterizerState(cull, FillMode.Solid, true, false, true, false));
            return pixel => factory.CreatePipeline(stage, pixel, stage.InputLayout, blend, depth, sides, new Viewport(0, 0, 1, 1), PrimitiveTopology.TriangleList);
        }
    }

    /// <summary>How many scripts are compiled for how many passes. For tests and measuring.</summary>
    public int ScriptCount => _scripts.Values.Count(script => script.Set != null);

    /// <summary>Whether some script is still being compiled. For tests and measuring.</summary>
    public bool IsCompiling => _scripts.Values.Any(script => script is { Set: null, Problem: null });

    /// <summary>Another number whenever a script has become ready to draw with.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>Hears about the shader of a script that a graphics card refuses. Then what was drawn before stays. The first is the text of the script.</summary>
    public Action<string, Exception>? ScriptFailed
    {
        get;
        init;
    }

    /// <summary>The pipelines for the faces that a script calculates, or null as long as they are not ready. Never waits for them.</summary>
    /// <param name="pass">What to draw.</param>
    /// <param name="isFinished">See <see cref="Of(LookPass, bool, bool)" />.</param>
    /// <param name="script">The script.</param>
    /// <param name="colors">What is drawn into.</param>
    /// <param name="depth">The same for the depth.</param>
    /// <param name="isGround">See <see cref="Of(LookPass, bool, bool)" />.</param>
    public PipelineSet? Of(FacePass pass, bool isFinished, ScriptShader script, IReadOnlyList<TextureView> colors, TextureView? depth, bool isGround = false)
    {
        var asked = (new ByReference(pass.Shader ?? ""), new ByReference(pass.Functions), pass.Blend, pass.Test, pass.Which, isFinished, new ByReference(script), isGround);
        if (_found.TryGetValue(asked, out var made))
        {
            return made.Set;
        }

        var key = (LookShaders.PixelOf(pass), pass.Blend, pass.Test, pass.Which, isFinished, script.Text, isGround);
        if (!_scripts.TryGetValue(key, out made))
        {
            _scripts.Add(key, made = new ScriptSet(PartsOf(pass, isFinished, isGround), LookShaders.PixelOf(pass, script, isCut), script.Text, [.. colors], depth, isGround));
            _isChanged = true;
            Start();
        }

        _found.Add(asked, made);
        return made.Set;
    }

    /// <summary>Something is drawn with other scripts than before, so some may not be needed any more.</summary>
    public void Notice()
    {
        _isChanged = true;
    }

    /// <summary>Takes over what was compiled and begins with the next. Call it once per frame.</summary>
    /// <param name="versions">The scripts that are still drawn. Only asked for when something has changed.</param>
    public void Follow(IEnumerable<MaterialScript> versions)
    {
        if (_scripts.Count == 0 || !_isChanged)
        {
            return;
        }

        _found.Clear();
        var used = versions.Select(script => script.Shader.Text).ToHashSet();
        foreach (var (key, script) in _scripts.ToList())
        {
            if (script is { Work.IsCompleted: true })
            {
                script.Finish();
                Version++;
                if (script.Problem != null)
                {
                    ScriptFailed?.Invoke(script.Text, script.Problem);
                }
            }

            if (script.Work == null && !used.Contains(script.Text))
            {
                script.Dispose();
                _scripts.Remove(key);
            }
        }

        Start();
        _isChanged = _scripts.Values.Any(script => script.Work != null);
    }

    // Beside the window where the backend allows it. Otherwise one in each frame, so that the window goes on in between.
    private void Start()
    {
        foreach (var script in _scripts.Values.Where(script => script is { Work: null, Set: null, Problem: null }))
        {
            if (_scripts.Values.Count(other => other.Work != null) >= (factory.CanCompileAnywhere ? Workers : 1))
            {
                return;
            }

            if (factory.CanCompileAnywhere)
            {
                script.Work = Task.Run(() => script.Compile(factory));
                continue;
            }

            script.Compile(factory);
            script.Work = Task.CompletedTask;
        }
    }

    /// <summary>Forgets all passes, because looks have come or gone. What is still needed is compiled again.</summary>
    public void Clear()
    {
        foreach (var script in _scripts.Values)
        {
            script.Work?.Wait(); // It uses the vertex shaders of the others.
            script.Finish();
            script.Dispose();
        }

        _scripts.Clear();
        _found.Clear();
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
            LookDepth.InFront or LookDepth.Near => factory.CreateDepthStencilState(true, false, ComparisonFunction.LessEqual),
            LookDepth.Behind => factory.CreateDepthStencilState(true, false, ComparisonFunction.Greater),
            _ => factory.CreateDepthStencilState(false, false, ComparisonFunction.Always)
        });
    }

    /// <summary>The pipelines of a pass for one script. They differ from those of the pass only in the pixel shader.</summary>
    private sealed class ScriptSet(Func<Shader, IPipeline>[] parts, string pixel, string text, TextureView[] colors, TextureView? depth, bool isGround) : IDisposable
    {
        private readonly List<IDisposable> _made = [];
        private PipelineSet? _compiled;
        private Exception? _failed;

        /// <summary>The text of the script itself.</summary>
        public string Text => text;

        /// <summary>Set while somebody else compiles.</summary>
        public Task? Work
        {
            get;
            set;
        }

        /// <summary>Set when it can be drawn with.</summary>
        public PipelineSet? Set
        {
            get;
            private set;
        }

        public Exception? Problem
        {
            get;
            private set;
        }

        // On any thread. Nobody else reads the fields until the work is done.
        public void Compile(IGraphicsFactory factory)
        {
            try
            {
                var shader = factory.CreateShader(ShaderStage.Pixel, pixel, isGround ? VertexType.Unknown : VertexType.PositionTextureNormalTangent, []);
                _made.Add(shader);
                _compiled = isGround ? new PipelineSet(Make(parts[0]), null!, null!) : new PipelineSet(Make(parts[0]), Make(parts[1]), Make(parts[2]));

                IPipeline Make(Func<Shader, IPipeline> part)
                {
                    var pipeline = part(shader);
                    _made.Add(pipeline);
                    pipeline.Prepare(colors, depth!, isGround ? 0 : Unsafe.SizeOf<SkinBatch.Vertex>());
                    return pipeline;
                }
            }
            catch (Exception exception)
            {
                _failed = exception;
            }
        }

        // On the main thread, after the work.
        public void Finish()
        {
            (Work, Problem) = (null, _failed);
            if (_failed == null)
            {
                Set = _compiled;
                return;
            }

            Dispose();
        }

        public void Dispose()
        {
            foreach (var made in Enumerable.Reverse(_made))
            {
                made.Dispose();
            }

            _made.Clear();
            (_compiled, Set) = (null, null);
        }
    }

    // Records are the same when all their values are. Here only the very same one is meant, which is quick to see.
    private readonly struct ByReference(object of) : IEquatable<ByReference>
    {
        private readonly object _of = of;

        public bool Equals(ByReference other)
        {
            return ReferenceEquals(_of, other._of);
        }

        public override bool Equals(object? other)
        {
            return other is ByReference reference && Equals(reference);
        }

        public override int GetHashCode()
        {
            return RuntimeHelpers.GetHashCode(_of);
        }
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
