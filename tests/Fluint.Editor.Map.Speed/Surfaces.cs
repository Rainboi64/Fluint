//
// Surfaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Scripts.Tests;

namespace Fluint.Editor.Map.Speed;

/// <summary>Calculates surfaces of scripts with the graphics card and in .NET, at the same points, and says how far they are apart.</summary>
internal static class Surfaces
{
    private const int Side = 64, Rows = 6;

    // A step, such as that of round-down, is sometimes one point further with fewer digits.
    private const double MostApart = 0.002, MostSteps = 0.01;

    // Every pixel is one point. What it writes is how far it is from what .NET has found out: red in all, green 1 where it is too far.
    private static string PixelOf(ScriptShader shader)
    {
        return $$"""
            UNIFORM_BLOCK(3, Settings) { vec4 script_settings[{{ScriptShader.MostSettings}}]; };
            STRUCTURED_BUFFER(0, u_points);
            {{shader.Text}}
            layout(location = 0) out vec4 o_color;
            void main()
            {
                int first = (int(gl_FragCoord.x) + int(gl_FragCoord.y) * {{Side}}) * {{Rows}};
                vec4 at = STRUCTURED_LOAD(u_points, first);
                vec4 on = STRUCTURED_LOAD(u_points, first + 1);
                vec4 facing = STRUCTURED_LOAD(u_points, first + 2);
                vec4 wanted = STRUCTURED_LOAD(u_points, first + 3);
                vec4 others = STRUCTURED_LOAD(u_points, first + 4);
                vec3 color; float roughness, metalness, bumps, glow, transparency;
                script_surface(at.xyz, on.xyz, facing.xyz, at.w, color, roughness, metalness, bumps, glow, transparency);
                vec3 a = abs(color - wanted.xyz);
                vec4 b = abs(vec4(roughness, metalness, bumps, transparency) - others);
                float apart = max(max(max(a.x, a.y), a.z), max(max(max(b.x, b.y), max(b.z, b.w)), abs(glow - wanted.w)));
                o_color = vec4(clamp(apart / {{MostApart}}, 0.0, 1.0), apart <= {{MostApart}} ? 0.0 : 1.0, 0.0, 1.0);
            }
            """;
    }

    /// <returns>1 when one of them is wrong.</returns>
    public static int Compare(Lab lab)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "samples", "materials", "materials");
        var samples = Directory.GetFiles(folder, "*.script").Order().Select(file => (Name: Path.GetFileNameWithoutExtension(file), Text: File.ReadAllText(file))).Where(one => !one.Text.Contains("\"box\":\"image\""));
        var isWrong = false;
        foreach (var (name, text) in SurfaceCases.All.Concat(samples))
        {
            var script = lab.Get<IScriptChecker>().Check("materials/test.script", lab.Get<IScriptFormat>().Read("materials/test.script", Encoding.UTF8.GetBytes(text)), path => throw new InvalidOperationException(path), RunLimits.For(null, null), out var problems)
                         ?? throw new InvalidOperationException($"{name}: {string.Join(' ', problems)}");
            var shader = lab.Get<IScriptShaders>().Compile(script, out problems) ?? throw new InvalidOperationException($"{name}: {string.Join(' ', problems)}");
            var points = new ScriptPoint[Side * Side];
            var random = new Random(7);
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = new ScriptPoint(new Vector3(Next(20), Next(20), Next(20)), new Vector2(Next(4), Next(4)), Vector3.Normalize(new Vector3(Next(1), Next(1), Next(1) + 1.01f)), 1.5);
            }

            var looks = new ScriptLook[points.Length];
            lab.Get<IScriptSurfaces>().Compile(script, PropertyMap.Empty, _ => null)(points, looks);
            var (wrong, most, compiled) = Draw(lab, shader, points, looks);
            isWrong |= wrong > MostSteps;
            if (name == "noise" && Draw(lab, shader, points, [.. looks.Select(look => look with { Glow = look.Glow + 0.01 })]).Wrong < 1)
            {
                throw new InvalidOperationException("It does not see that something is wrong, so nothing it says counts.");
            }

            Console.WriteLine($"{name,-16} {(wrong > MostSteps ? "WRONG" : "same"),-6} {wrong,7:P2} of the points are more than {MostApart} apart, the others at most {most:0.00000}; compiled in {compiled,6:0.0} ms");

            float Next(float around) => (random.NextSingle() * 2 - 1) * around;
        }

        return isWrong ? 1 : 0;
    }

    private static (double Wrong, double Most, double Compiled) Draw(Lab lab, ScriptShader shader, ScriptPoint[] points, ScriptLook[] looks)
    {
        var data = new Vector4[points.Length * Rows];
        for (var i = 0; i < points.Length; i++)
        {
            var (point, look) = (points[i], looks[i]);
            data[i * Rows] = new Vector4(point.At, (float)point.Time);
            data[i * Rows + 1] = new Vector4(point.On.X, point.On.Y, 0, 0);
            data[i * Rows + 2] = new Vector4(point.Facing, 0);
            data[i * Rows + 3] = new Vector4(look.Color.Red, look.Color.Green, look.Color.Blue, (float)look.Glow);
            data[i * Rows + 4] = new Vector4((float)look.Roughness, (float)look.Metalness, (float)look.Bumps, (float)look.Transparency);
        }

        var factory = lab.Factory;
        using var buffer = factory.CreateStructuredBuffer();
        buffer.UpdateData(data, data.Length);
        var numbers = new Settings();
        for (var i = 0; i < shader.Settings.Length; i++)
        {
            numbers.Values[i] = shader.Settings[i].Default;
        }

        using var settings = factory.CreateConstantBuffer(numbers);
        using var target = factory.CreateSwapchain(new SwapChainDescriptor(Side, Side, true, false, SwapEffect.Discard));
        var watch = Stopwatch.StartNew();
        using var vertex = factory.CreateShader(ShaderStage.Vertex, "void main() { gl_Position = vec4(VERTEX_ID == 1 ? 3.0 : -1.0, VERTEX_ID == 2 ? 3.0 : -1.0, 0.0, 1.0); }", VertexType.Unknown, []);
        using var pixel = factory.CreateShader(ShaderStage.Pixel, PixelOf(shader), VertexType.Unknown, []);
        using var blend = factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add);
        using var depth = factory.CreateDepthStencilState(false, false, ComparisonFunction.Always);
        using var sides = factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, false, false);
        using var pipeline = factory.CreatePipeline(vertex, pixel, vertex.InputLayout, blend, depth, sides, new Viewport(0, 0, Side, Side), PrimitiveTopology.TriangleList);
        var list = factory.CreateCommandList();
        list.Begin("surface", pipeline);
        list.SetRenderTarget(target.TextureView, target.DepthStencilView);
        list.SetViewport(new Viewport(0, 0, Side, Side));
        list.SetConstantBuffer(settings, 3);
        list.UpdateConstantBuffer(settings, in numbers);
        list.SetStructuredBuffer(buffer, 0);
        list.Draw(3);
        list.End();
        list.Submit();
        target.Present();
        var pixels = lab.Read(target.TextureView);
        watch.Stop();
        var rows = Enumerable.Range(0, points.Length).ToList();
        var wrong = rows.Count(i => pixels[i * 4 + 1] > 128);
        return (wrong / (double)points.Length, rows.Where(i => pixels[i * 4 + 1] <= 128).Select(i => pixels[i * 4]).DefaultIfEmpty().Max() / 255.0 * MostApart, watch.Elapsed.TotalMilliseconds);
    }

    private struct Settings
    {
        public SettingValues Values;
    }

    [System.Runtime.CompilerServices.InlineArray(ScriptShader.MostSettings)]
    private struct SettingValues
    {
        private Vector4 _first;
    }
}
