//
// GroundBatch.cs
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
using Fluint.Editor.Map.Scene;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The ground of a level on the graphics card.</summary>
/// <remarks>
///     Ground can have millions of corners, but a stroke of the hand changes only a few of them. So it is in the tiles of its <see cref="GroundHeights" />,
///     each with a small buffer of its own, and a tile is sent only when it or one beside it is another one than before. A corner has its height and
///     where it looks. Its place follows from its number.
/// </remarks>
internal sealed class GroundBatch(IGraphicsFactory factory) : IDisposable
{
    // So that no block and no copy has the same number in a picture as ground.
    private const int FirstNumber = 1 << 20;

    private readonly Dictionary<SceneObject, Shown> _shown = [];
    private readonly Dictionary<(int, int), (IIndexBuffer Buffer, int Count)> _squares = [];
    private int _last;

    /// <summary>How many tiles were sent in total. For measuring and tests.</summary>
    public int Tiles
    {
        get;
        private set;
    }

    /// <summary>The materials of all ground that is not hidden.</summary>
    public IReadOnlyList<string> Materials
    {
        get;
        private set;
    } = [];

    /// <summary>The lines around it.</summary>
    public IEnumerable<BlockBatch> LinesIn(ViewCut cut)
    {
        foreach (var (item, shown) in _shown)
        {
            if (cut.Sees(item.DrawnBounds.Min, item.DrawnBounds.Max))
            {
                yield return shown.Border;
            }
        }
    }

    /// <summary>Follows the level. Call it when something in it has changed.</summary>
    /// <returns>Whether anything was sent.</returns>
    public bool Update(MapScene scene, Palette palette)
    {
        if (_shown.Count == 0 && scene.Grounds.Count == 0)
        {
            return false;
        }

        var changed = false;
        foreach (var gone in _shown.Keys.Where(item => item.IsHidden || !scene.Grounds.Contains(item)).ToList())
        {
            _shown.Remove(gone, out var shown);
            shown!.Dispose();
            changed = true;
        }

        foreach (var item in scene.Grounds.Where(item => !item.IsHidden))
        {
            if (!_shown.TryGetValue(item, out var shown))
            {
                _shown.Add(item, shown = new Shown(FirstNumber + ++_last, factory));
            }

            changed |= shown.Update(item, palette, factory, out var sent);
            Tiles += sent;
        }

        Materials = [.. _shown.Keys.Select(item => item.GroundMaterial).Distinct()];
        return changed;
    }

    /// <summary>Draws what a view may see of it.</summary>
    /// <param name="commands">A pipeline with the vertex shader for ground is begun on it.</param>
    /// <param name="cut">The view.</param>
    /// <param name="material">Only what has this one, or null for all.</param>
    /// <param name="buffer">For the numbers of each tile.</param>
    /// <param name="constants">The matrices, and the size and colour of an image.</param>
    /// <param name="numberOf">Gives the number of a material, see <see cref="ShapeStore.Materials" />.</param>
    /// <returns>Whether there was anything.</returns>
    public bool Draw(ICommandList commands, ViewCut cut, string? material, IConstantBuffer buffer, GroundConstants constants, Func<string, int> numberOf)
    {
        var isSeen = false;
        foreach (var (item, shown) in _shown.Where(one => material == null || one.Key.GroundMaterial == material))
        {
            var form = item.Ground!;
            constants.Grid = new Vector4(form.At.X, form.At.Z, form.Heights.CellSize, shown.Number);
            constants.Count = new Vector4(form.Heights.East, form.Heights.South, numberOf(item.GroundMaterial), 0);
            foreach (var tile in shown.Tiles)
            {
                if (!cut.Sees(tile.Low, tile.High))
                {
                    continue;
                }

                var (indices, count) = SquaresOf(tile.Width, tile.Depth);
                constants.Tile = new Vector4(tile.East, tile.South, tile.Width + 1, 0);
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
        foreach (var shown in _shown.Values)
        {
            shown.Dispose();
        }

        _shown.Clear();
        foreach (var (buffer, _) in _squares.Values)
        {
            buffer.Dispose();
        }

        _squares.Clear();
    }

    private sealed class Shown(int number, IGraphicsFactory factory) : IDisposable
    {
        private HeightField? _form;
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

        public bool Update(SceneObject item, Palette palette, IGraphicsFactory makes, out int sent)
        {
            sent = 0;
            var form = item.Ground!;
            if (ReferenceEquals(form, _form) && palette.Version == _palette)
            {
                return false;
            }

            var before = _form;
            if (before == null || (before.Heights.East, before.Heights.South) != (form.Heights.East, form.Heights.South))
            {
                Forget();
                Tiles = [.. Enumerable.Range(0, form.Heights.Tiles.Count).Select(tile => new Tile(form, tile))];
            }

            // The corners have their height in the level, and where they look depends on the size of a cell.
            var isElsewhere = before == null || before.At != form.At || before.Heights.CellSize != form.Heights.CellSize;
            (_form, _palette) = (form, palette.Version);
            Border.Clear();
            LevelGeometry.AddLines(Border.Lines, item, palette.Wire, 1);
            Border.Upload();

            var wanted = Tiles.Where(tile => isElsewhere || tile.IsOther(before!.Heights, form.Heights)).ToList();
            Parallel.ForEach(wanted, tile => tile.Calculate(form));
            foreach (var tile in wanted.Where(tile => tile.IsChanged))
            {
                tile.Send(makes);
                sent++;
            }

            return true;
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
        // Its last corners belong to cells of the tiles beside it, and where they look depends on one more.
        private readonly int[] _around;
        private readonly Vector4[] _corners;

        public Tile(HeightField form, int tile)
        {
            var heights = form.Heights;
            var (x, z) = (tile % heights.TilesEast, tile / heights.TilesEast);
            (East, South) = (x * GroundHeights.TileSide, z * GroundHeights.TileSide);
            // There is one more square than there are cells, since the border is half a cell away from the last middles.
            (Width, Depth) = ((x == heights.TilesEast - 1 ? form.East : East + GroundHeights.TileSide) - East, (z == heights.TilesSouth - 1 ? form.South : South + GroundHeights.TileSide) - South);
            _around = [.. from down in Enumerable.Range(z - 1, 3) from right in Enumerable.Range(x - 1, 3)
                where right >= 0 && down >= 0 && right < heights.TilesEast && down < heights.TilesSouth select right + down * heights.TilesEast];
            _corners = new Vector4[(Width + 1) * (Depth + 1)];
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

        /// <summary>Whether <see cref="Calculate" /> found something else than what was sent.</summary>
        public bool IsChanged
        {
            get;
            private set;
        } = true;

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

        public bool IsOther(GroundHeights before, GroundHeights now)
        {
            return _around.Any(tile => !ReferenceEquals(before.Tiles[tile], now.Tiles[tile]));
        }

        // On any thread.
        public void Calculate(HeightField form)
        {
            var (least, most) = (float.MaxValue, float.MinValue);
            var i = 0;
            for (var south = South; south <= South + Depth; south++)
            {
                for (var east = East; east <= East + Width; east++)
                {
                    var (height, normal) = (form.HeightOf(east, south), form.NormalAt(east, south));
                    (least, most) = (Math.Min(least, height), Math.Max(most, height));
                    var corner = new Vector4(height, normal.X, normal.Z, 0);
                    IsChanged |= _corners[i] != corner;
                    _corners[i++] = corner;
                }
            }

            (Low, High) = (new Vector3(form.XOf(East), least, form.ZOf(South)), new Vector3(form.XOf(East + Width), most, form.ZOf(South + Depth)));
        }

        public void Send(IGraphicsFactory factory)
        {
            Buffer ??= factory.CreateStructuredBuffer();
            Buffer.UpdateData(_corners, _corners.Length);
            IsChanged = false;
        }
    }
}
