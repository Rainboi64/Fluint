//
// SurfaceBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Editor.Map.Scene;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The grounds of a level on the graphics card.</summary>
/// <remarks>
///     A ground with a million cells changes in every beat while a level plays, but mostly only here and there. So it is in the tiles of its
///     grid, each with a small buffer of its own, and a tile is sent only when a corner in it is another one than before. A corner has its
///     height, where it looks, and the values of the level that the material reads there. Its place follows from its number.
/// </remarks>
internal sealed class SurfaceBatch(IGraphicsFactory factory, MaterialTextures textures) : IDisposable
{
    // So that no block and no copy has the same number in a picture as a ground.
    private const int FirstNumber = 1 << 20;

    private readonly Dictionary<SceneObject, Ground> _grounds = [];
    private readonly Dictionary<(int, int), (IIndexBuffer Buffer, int Count)> _squares = [];
    private int _last;

    /// <summary>How many tiles were sent in total. For measuring and tests.</summary>
    public int Tiles
    {
        get;
        private set;
    }

    /// <summary>The materials of the grounds that are not hidden.</summary>
    public IReadOnlyList<string> Materials
    {
        get;
        private set;
    } = [];

    /// <summary>Their borders.</summary>
    public IEnumerable<BlockBatch> LinesIn(ViewCut cut)
    {
        foreach (var (item, ground) in _grounds)
        {
            if (cut.Sees(item.DrawnBounds.Min, item.DrawnBounds.Max))
            {
                yield return ground.Border;
            }
        }
    }

    /// <summary>Follows the level, once per frame.</summary>
    /// <returns>Whether anything was sent.</returns>
    public bool Update(MapScene scene, Palette palette)
    {
        return (_grounds.Count > 0 || scene.Surfaces.Count > 0) && Follow(scene, palette);
    }

    // Most levels have no ground, and this is asked for every picture.
    private bool Follow(MapScene scene, Palette palette)
    {
        var changed = false;
        foreach (var gone in _grounds.Keys.Where(item => item.IsHidden || !scene.Surfaces.Contains(item)).ToList())
        {
            _grounds.Remove(gone, out var ground);
            ground!.Dispose();
            changed = true;
        }

        foreach (var item in scene.Surfaces.Where(item => !item.IsHidden))
        {
            if (!_grounds.TryGetValue(item, out var ground))
            {
                _grounds.Add(item, ground = new Ground(FirstNumber + ++_last, factory));
            }

            var sent = ground.Update(item, scene.Document!, textures.SharedOf(item.SurfaceMaterial), palette, factory);
            Tiles += sent;
            changed |= sent > 0;
        }

        if (!Materials.ToHashSet(StringComparer.Ordinal).SetEquals(_grounds.Keys.Select(item => item.SurfaceMaterial)))
        {
            Materials = [.. _grounds.Keys.Select(item => item.SurfaceMaterial).Distinct()];
        }

        return changed;
    }

    /// <summary>Draws what a view may see of them.</summary>
    /// <param name="commands">A pipeline with the vertex shader for grounds is begun on it.</param>
    /// <param name="cut">The view.</param>
    /// <param name="material">Only those with this one, or null for all.</param>
    /// <param name="buffer">For the numbers of each tile.</param>
    /// <param name="constants">The matrices, and the size and colour of an image.</param>
    /// <param name="numberOf">Gives the number of a material, see <see cref="ShapeStore.Materials" />.</param>
    /// <returns>Whether there was anything.</returns>
    public bool Draw(ICommandList commands, ViewCut cut, string? material, IConstantBuffer buffer, SurfaceConstants constants, Func<string, int> numberOf)
    {
        var isSeen = false;
        foreach (var (item, ground) in _grounds.Where(ground => material == null || ground.Key.SurfaceMaterial == material))
        {
            var info = item.Surface!.Field.Info;
            constants.Grid = new Vector4(info.At.X, info.At.Z, info.CellSize, ground.Number);
            constants.Count = new Vector4(info.East, info.South, numberOf(item.SurfaceMaterial), 0);
            foreach (var tile in ground.Tiles)
            {
                if (!cut.Sees(tile.Low, tile.High))
                {
                    continue;
                }

                var (indices, count) = SquaresOf(tile.Width, tile.Depth);
                constants.Tile = new Vector4(tile.East, tile.South, tile.Width + 1, ground.Entries);
                commands.UpdateConstantBuffer(buffer, in constants);
                commands.SetStructuredBuffer(tile.Buffer!, 0);
                commands.SetIndexBuffer(indices);
                commands.DrawIndexed(count, 0, 0);
                isSeen = true;
            }
        }

        return isSeen;
    }

    // Two triangles for a square, divided as everywhere else: see HeightField.
    private (IIndexBuffer Buffer, int Count) SquaresOf(int width, int depth)
    {
        if (!_squares.TryGetValue((width, depth), out var known))
        {
            var indices = new ushort[width * depth * 6];
            var i = 0;
            for (var south = 0; south < depth; south++)
            {
                for (var east = 0; east < width; east++)
                {
                    var a = (ushort)(east + (width + 1) * south);
                    var (b, c, d) = ((ushort)(a + 1), (ushort)(a + width + 1), (ushort)(a + width + 2));
                    foreach (var corner in (ReadOnlySpan<ushort>)[a, c, d, a, d, b])
                    {
                        indices[i++] = corner;
                    }
                }
            }

            _squares.Add((width, depth), known = (factory.CreateIndexBuffer(indices), indices.Length));
        }

        return known;
    }

    public void Dispose()
    {
        foreach (var ground in _grounds.Values)
        {
            ground.Dispose();
        }

        _grounds.Clear();
        foreach (var (buffer, _) in _squares.Values)
        {
            buffer.Dispose();
        }

        _squares.Clear();
    }

    /// <summary>What the material reads: the cells of a value, or one number for all.</summary>
    private readonly record struct Source(LevelField? Field, float Number)
    {
        public static Source Of(LevelValues values, ScriptShaderValue value)
        {
            return values.FieldOf(value.Name) is { } field ? new Source(field, value.Default)
                : new Source(null, values.ValueOf(value.Name) is { } json ? (float)LevelValues.NumberOf(json) : value.Default);
        }

        public bool HasGridOf(LevelField height)
        {
            return Field != null && Field.Info.East == height.Info.East && Field.Info.South == height.Info.South && Field.Info.Up == 1 && Field.Info.CellSize == height.Info.CellSize
                   && Exact.Same(Field.Info.At, height.Info.At);
        }
    }

    private sealed class Ground(int number, IGraphicsFactory factory) : IDisposable
    {
        private HeightField? _form;
        private ImmutableArray<ScriptShaderValue> _shared = [];
        private Source[] _sources = [];
        private long _shown = -1;
        private int _palette = -1;

        public int Number => number;

        public Tile[] Tiles
        {
            get;
            private set;
        } = [];

        public BlockBatch Border
        {
            get;
        } = new(factory);

        /// <summary>How many times four numbers a corner has.</summary>
        public int Entries => 1 + (_sources.Length + 3) / 4;

        public int Update(SceneObject item, LevelDocument document, ImmutableArray<ScriptShaderValue> shared, Palette palette, IGraphicsFactory makes)
        {
            var form = item.Surface!;
            var sources = shared.Select(value => Source.Of(document.Values, value)).ToArray();
            if (!ReferenceEquals(form, _form) || shared != _shared || !sources.AsSpan().SequenceEqual(_sources))
            {
                if (!ReferenceEquals(form, _form))
                {
                    Forget();
                    Tiles = [.. Enumerable.Range(0, form.Field.Tiles.Count).Select(tile => new Tile(form, tile))];
                }

                foreach (var tile in Tiles)
                {
                    tile.Shown = -1;
                }

                (_form, _shared, _sources, _shown) = (form, shared, sources, -1);
            }

            var version = form.Field.Version + sources.Sum(source => source.Field?.Version ?? 0);
            if (version == _shown && palette.Version == _palette)
            {
                return 0;
            }

            (_shown, _palette) = (version, palette.Version);
            Border.Clear();
            LevelGeometry.AddLines(Border.Lines, item, palette.Wire, 1);
            Border.Upload();

            var wanted = Tiles.Where(tile => tile.IsOld(form.Field, sources)).ToList();
            Parallel.ForEach(wanted, tile => tile.Calculate(form, sources, Entries));
            var sent = 0;
            foreach (var tile in wanted)
            {
                sent += tile.Send(makes) ? 1 : 0;
            }

            return Math.Max(sent, 1); // The border.
        }

        public void Dispose()
        {
            Forget();
            Border.Dispose();
        }

        private void Forget()
        {
            foreach (var tile in Tiles)
            {
                tile.Buffer?.Dispose();
            }

            Tiles = [];
        }
    }

    private sealed class Tile
    {
        private readonly int[] _around;
        private bool _isChanged;
        private Vector4[] _sent = [], _next = [];
        private long _version;

        public Tile(HeightField form, int tile)
        {
            var (x, z) = (tile % form.Field.TilesEast, tile / form.Field.TilesEast);
            (East, South) = (x * LevelField.TileSide, z * LevelField.TileSide);
            // There is one more square than there are cells, since the border is half a cell away from the last middles.
            (Width, Depth) = ((x == form.Field.TilesEast - 1 ? form.East : East + LevelField.TileSide) - East, (z == form.Field.TilesSouth - 1 ? form.South : South + LevelField.TileSide) - South);
            _around = [.. from down in Enumerable.Range(z - 1, 3) from right in Enumerable.Range(x - 1, 3)
                where right >= 0 && down >= 0 && right < form.Field.TilesEast && down < form.Field.TilesSouth select right + down * form.Field.TilesEast];
        }

        public int East
        {
            get;
        }

        public int South
        {
            get;
        }

        /// <summary>In squares.</summary>
        public int Width
        {
            get;
        }

        public int Depth
        {
            get;
        }

        public Vector3 Low
        {
            get;
            private set;
        }

        public Vector3 High
        {
            get;
            private set;
        }

        public IStructuredBuffer? Buffer
        {
            get;
            private set;
        }

        public long Shown
        {
            get;
            set;
        } = -1;

        // Its last corners belong to cells of the tiles beside it, and where they look depends on one more.
        public bool IsOld(LevelField height, Source[] sources)
        {
            _version = _around.Sum(tile => height.Tiles[tile]);
            foreach (var source in sources)
            {
                _version += source.Field == null ? 0 : source.HasGridOf(height) ? _around.Sum(tile => source.Field.Tiles[tile]) : source.Field.Version;
            }

            return _version != Shown;
        }

        // On any thread.
        public void Calculate(HeightField form, Source[] sources, int entries)
        {
            Shown = _version;
            var length = (Width + 1) * (Depth + 1) * entries;
            _next = _next.Length == length ? _next : new Vector4[length];
            var isSame = Array.ConvertAll(sources, source => source.HasGridOf(form.Field));
            var (least, most) = (float.MaxValue, float.MinValue);
            var i = 0;
            for (var south = South; south <= South + Depth; south++)
            {
                for (var east = East; east <= East + Width; east++)
                {
                    var (height, normal) = (form.HeightOf(east, south), form.NormalAt(east, south));
                    (least, most) = (Math.Min(least, height), Math.Max(most, height));
                    _next[i++] = new Vector4(height, normal.X, normal.Z, 0);
                    for (var first = 0; first < sources.Length; first += 4)
                    {
                        var four = Vector4.Zero;
                        for (var k = 0; k < 4 && first + k < sources.Length; k++)
                        {
                            var source = sources[first + k];
                            four[k] = source.Field is not { } field ? source.Number
                                : isSame[first + k] ? (float)field[form.CellOf(east, south)]
                                : field.CellAt(form.CornerAt(east, south)) is var cell and >= 0 ? (float)field[cell] : source.Number;
                        }

                        _next[i++] = four;
                    }
                }
            }

            (Low, High) = (new Vector3(form.XOf(East), least, form.ZOf(South)), new Vector3(form.XOf(East + Width), most, form.ZOf(South + Depth)));
            _isChanged = !MemoryMarshal.AsBytes(_next.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(_sent.AsSpan()));
        }

        public bool Send(IGraphicsFactory factory)
        {
            if (!_isChanged)
            {
                return false;
            }

            Buffer ??= factory.CreateStructuredBuffer();
            Buffer.UpdateData(_next, _next.Length);
            (_sent, _next) = (_next, _sent);
            return true;
        }
    }
}
