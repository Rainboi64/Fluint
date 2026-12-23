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
        Assert.Equal(0xF2B155u, theme.Palette.Accent);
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
        using var renderer = new MapRenderer(graphics.Factory, new Palette(new ThemeValues()));
        var view = map.Map.ViewOf(LevelView.Perspective)!;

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

    /// <summary>A graphics card that only remembers which triangles it was given.</summary>
    private sealed class FakeGraphics
    {
        private readonly List<Buffer> _buffers = [];

        public FakeGraphics()
        {
            Factory = Idle.Of<IGraphicsFactory>(type => type == typeof(IVertexBuffer) ? Add() : null);
        }

        public IGraphicsFactory Factory { get; }

        public Vector4[] Faces()
        {
            return [.. _buffers.SelectMany(buffer => buffer.Colors)];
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

        public int VertexStride => 0;

        public void Initialize<T>(ReadOnlySpan<T> vertices) where T : unmanaged
        {
            Colors = [.. MemoryMarshal.Cast<T, PositionColorVertex>(vertices).ToArray().Select(vertex => vertex.Color)];
        }

        public void Dispose()
        {
        }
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
