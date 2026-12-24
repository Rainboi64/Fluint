//
// ThemeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A changed theme reaches everything the map editor made with the old one.</summary>
public class ThemeTests
{
    private static ThemeValues With(int version, params (string Name, string Text)[] changes)
    {
        return new ThemeValues().With(changes.Select(change => KeyValuePair.Create(ThemeRole.Find(change.Name)!, change.Text)), version);
    }

    [Fact]
    public void PanelsFollowTheTheme()
    {
        var theme = new Theme(new ThemeValues());
        Assert.Equal(0xB79CF0u, theme.Palette.Accent);
        Assert.Equal((8, 12), (theme.Space, theme.Padding));

        theme.Update(With(1, ("accent", "#800080"), ("item_spacing", "3 4"), ("window_padding", "5 6")));
        Assert.Equal(0x800080u, theme.Palette.Accent);
        Assert.Equal((3, 5), (theme.Space, theme.Padding));
    }

    [Fact]
    public void AViewIsDrawnAgainWhenOnlyTheThemeChanged()
    {
        using var map = new MapDriver();
        map.Box("box", Vector3.Zero, Vector3.One);
        var graphics = new FakeGraphics();
        using var renderer = new MapRenderer(graphics.Factory, map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        var view = map.Map.ViewOf(LevelView.Perspective.Id())!;

        Draw(new ThemeValues());
        Draw(new ThemeValues());
        Assert.Equal((1, 1), renderer.Work);
        var before = graphics.Faces();

        // A face without a material has the colour "surface", which was copied to the graphics card.
        Draw(With(1, ("surface", "#800080")));
        Assert.Equal((2, 2), renderer.Work);
        var after = graphics.Faces();
        Assert.Equal(before.Length, after.Length);
        Assert.All(after, color => Assert.True(color.Y == 0 && color.X > 0 && color.X == color.Z, color.ToString()));

        Draw(With(1, ("surface", "#800080")));
        Assert.Equal((2, 2), renderer.Work);
        Draw(With(2));
        Assert.Equal(before, graphics.Faces());
        return;

        void Draw(ThemeValues theme)
        {
            renderer.Update(map.Map.Scene, new Palette(theme), [], [], StableId.None);
            renderer.Draw(view, new Vector2(1, 1), 1);
        }
    }

    [Fact]
    public void AViewIsDrawnAgainWhenOnlyTheFileOfAMaterialChanged()
    {
        using var map = new MapDriver();
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"create_box","min":[0,0,0],"max":[1,1,1],"material":"grass"}""").Ok);
        var graphics = new FakeGraphics();
        using var renderer = new MapRenderer(graphics.Factory, map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        Draw();
        var (revision, before) = (map.Document.Revision, graphics.Faces());

        map.Host.Project.Write("materials/grass.material", """{"fluint_material": 1, "surface": {"color": "#800080"}}"""u8.ToArray());
        Draw();
        Assert.Equal((2, 2), renderer.Work);
        Assert.Equal(revision, map.Document.Revision);
        Assert.All(graphics.Faces(), color => Assert.True(color.Y == 0 && color.X > 0 && color.X == color.Z, color.ToString()));
        Draw();
        Assert.Equal((2, 2), renderer.Work);

        map.Host.Project.Delete("materials/grass.material");
        Draw();
        Assert.Equal(before, graphics.Faces());
        return;

        void Draw()
        {
            map.Frame();
            renderer.Update(map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None);
            renderer.Draw(map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1);
        }
    }

    [Fact]
    public void AMaterialHasTheColourOfTheLevelAndNotOfTheTheme()
    {
        using var map = new MapDriver();
        Do("""{"op":"create_box","name":"lawn","min":[0,0,0],"max":[1,1,1],"material":"grass"}""");
        Do("""{"op":"create_box","name":"crate","min":[2,0,0],"max":[3,1,1],"material":"wood"}""");
        var materials = map.Host.Packet.GetSingleton<IMaterialPalette>();
        var graphics = new FakeGraphics();
        using var renderer = new MapRenderer(graphics.Factory, materials, new Palette(new ThemeValues()));
        var view = map.Map.ViewOf(LevelView.Perspective.Id())!;

        Draw(new ThemeValues());
        Assert.Equal((1, 1), renderer.Work);
        var (grass, wood) = (materials.Guess("grass"), materials.Guess("wood"));
        AssertColors(grass, wood);
        Assert.True(grass.G > grass.R && grass.G > grass.B);

        // Anybody may set it, here as an agent does.
        var objects = map.Map.Scene.Objects.Count;
        Do("""{"op":"set_material_color","material":"grass","color":"#800080"}""");
        Draw(new ThemeValues());
        Assert.Equal((2, 2), renderer.Work);
        AssertColors(new MaterialColor(0x80, 0, 0x80), wood);
        Assert.Equal(objects, map.Map.Scene.Objects.Count); // The setting is not an object that could be selected.

        Do("""{"op":"set_material_color","material":"grass","color":"#112233"}""");
        Draw(new ThemeValues());
        AssertColors(new MaterialColor(0x11, 0x22, 0x33), wood);

        // The theme has no say in it.
        Draw(With(1, ("surface", "#ff0000")));
        AssertColors(new MaterialColor(0x11, 0x22, 0x33), wood);

        Do("""{"op":"set_material_color","material":"grass","color":""}""");
        Draw(With(1, ("surface", "#ff0000")));
        AssertColors(grass, wood);
        return;

        // Not through the editor's own session.
        void Do(string edit)
        {
            var result = map.Host.Editor.ExecuteJson(LevelWorkspace.SessionFor(map.Document, "claude", LevelUserKind.Agent), edit);
            Assert.True(result.Ok, result.Error?.Message);
            map.Frame();
        }

        void Draw(ThemeValues theme)
        {
            renderer.Update(map.Map.Scene, new Palette(theme), [], [], StableId.None);
            renderer.Draw(view, new Vector2(1, 1), 1);
        }

        // Light makes a colour darker, but keeps its proportions.
        void AssertColors(params MaterialColor[] expected)
        {
            var hues = expected.Select(Hue).ToHashSet();
            Assert.Equal(hues, graphics.Faces().Select(color => Rounded(color.X, color.Y, color.Z)).ToHashSet());

            (double, double) Hue(MaterialColor color)
            {
                return Rounded(color.R, color.G, color.B);
            }

            (double, double) Rounded(float r, float g, float b)
            {
                return (Math.Round(r / (r + g + b), 3), Math.Round(g / (r + g + b), 3));
            }
        }
    }

    /// <summary>A graphics card that only remembers which triangles it was given.</summary>
    internal sealed class FakeGraphics
    {
        private readonly List<Buffer> _buffers = [];

        public FakeGraphics()
        {
            Factory = Idle.Of<IGraphicsFactory>(type => type == typeof(IVertexBuffer) ? Add() : type == typeof(TextureView) ? new NoPicture() : null);
        }

        public IGraphicsFactory Factory { get; }

        /// <summary>The colours of the corners of all other triangles, without light.</summary>
        public Vector4[] Faces()
        {
            return [.. _buffers.SelectMany(buffer => buffer.Colors), .. _buffers.Where(buffer => !HasImage(buffer)).SelectMany(buffer => buffer.Skins).Select(corner => new Vector4(Palette.Rgb((uint)corner.Facts.X), 1))];
        }

        /// <summary>The corners of triangles that show an image.</summary>
        public SkinBatch.Vertex[] Skins()
        {
            return [.. _buffers.Where(HasImage).SelectMany(buffer => buffer.Skins)];
        }

        private static bool HasImage(Buffer buffer)
        {
            return buffer.Skins.Any(corner => corner.Texture != Vector2.Zero);
        }

        private Buffer Add()
        {
            _buffers.Add(new Buffer());
            return _buffers[^1];
        }
    }

    private sealed class Buffer : IVertexBuffer
    {
        public Vector4[] Colors { get; private set; } = [];

        public SkinBatch.Vertex[] Skins { get; private set; } = [];

        public int VertexStride => 0;

        public void Initialize<T>(ReadOnlySpan<T> vertices) where T : unmanaged
        {
            if (typeof(T) == typeof(SkinBatch.Vertex))
            {
                Skins = MemoryMarshal.Cast<T, SkinBatch.Vertex>(vertices).ToArray();
                return;
            }

            Colors = [.. MemoryMarshal.Cast<T, PositionColorVertex>(vertices).ToArray().Select(vertex => vertex.Color)];
        }

        public void Dispose()
        {
            (Colors, Skins) = ([], []);
        }
    }

    private sealed class NoPicture : TextureView
    {
    }

    private sealed class NoShader : Shader
    {
        public override void Dispose()
        {
        }

        protected override void CompileFileInternal(ShaderStage shaderStage, string filePath, VertexType vertexType)
        {
        }

        protected override void CompileStringInternal(ShaderStage shaderStage, string shaderText, VertexType vertexType)
        {
        }
    }

    /// <summary>Does nothing, and answers with more objects that do nothing.</summary>
    public class Idle : DispatchProxy
    {
        private Func<Type, object?> _make = _ => null;

        public static T Of<T>(Func<Type, object?> make) where T : class
        {
            return (T)Of(typeof(T), make);
        }

        private static object Of(Type type, Func<Type, object?> make)
        {
            var result = Create(type, typeof(Idle));
            ((Idle)result)._make = make;
            return result;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var type = method!.ReturnType;
            return type == typeof(void) ? null
                : _make(type) ?? (type == typeof(Shader) ? new NoShader()
                    : type.IsInterface ? Of(type, _make)
                    : type.IsValueType ? Activator.CreateInstance(type) : null);
        }
    }
}
