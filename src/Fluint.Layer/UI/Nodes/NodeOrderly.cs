//
// NodeOrderly.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Nodes;

/// <summary>Puts boxes where they can be read.</summary>
/// <remarks>
///     What does something stands in lines from left to right, in the order in which it happens, and every way out has a line of its own below the one
///     before. What only works out a value stands below and to the left of the first box that needs it. What has nothing to do with each other is
///     below each other. The same boxes always get the same places.
/// </remarks>
public static class NodeOrderly
{
    private const float Across = 44;
    private const float Down = 26;
    private const float Apart = 60;

    public static IReadOnlyDictionary<string, Vector2> Tidy(NodeGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return new Work(graph).Run();
    }

    private sealed class Work
    {
        private readonly Dictionary<string, List<string>> _after = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _needs = new(StringComparer.Ordinal);
        private readonly HashSet<string> _isAfter = new(StringComparer.Ordinal);
        private readonly HashSet<string> _isNeeded = new(StringComparer.Ordinal);
        private readonly HashSet<string> _acts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector2> _places = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NodeShape> _shapes;
        private readonly NodeGraph _graph;
        private float _low;

        public Work(NodeGraph graph)
        {
            (_graph, _shapes) = (graph, NodeShape.Of(graph));
            foreach (var box in graph.Boxes)
            {
                (_after[box.Id], _needs[box.Id]) = ([], []);
                if (box.Inputs.Concat(box.Outputs).Any(pin => pin.IsOrder))
                {
                    _acts.Add(box.Id);
                }
            }

            // In the order of the pins, so that the first way out is the upper one.
            foreach (var wire in graph.Wires.Where(wire => _shapes.ContainsKey(wire.From.Box) && _shapes.ContainsKey(wire.To.Box))
                         .OrderBy(wire => _shapes[wire.From.Box].PlaceOf(wire.From)?.Y ?? 0).ThenBy(wire => _shapes[wire.To.Box].PlaceOf(wire.To)?.Y ?? 0))
            {
                if (_shapes[wire.From.Box].Outputs.FirstOrDefault(pin => pin.Id == wire.From.Pin)?.IsOrder == true)
                {
                    _after[wire.From.Box].Add(wire.To.Box);
                    _isAfter.Add(wire.To.Box);
                }
                else if (!_acts.Contains(wire.From.Box))
                {
                    _needs[wire.To.Box].Add(wire.From.Box);
                    _isNeeded.Add(wire.From.Box);
                }
            }
        }

        public IReadOnlyDictionary<string, Vector2> Run()
        {
            // Those that nothing leads to first, then what is left in a circle.
            var all = _graph.Boxes.OrderBy(box => box.Position.Y).ThenBy(box => box.Id, StringComparer.Ordinal).Select(box => box.Id).ToList();
            foreach (var box in all.Where(box => _acts.Contains(box) && !_isAfter.Contains(box)).Concat(all.Where(_acts.Contains)))
            {
                if (!_places.ContainsKey(box))
                {
                    var top = _low;
                    Line(box, 0, top);
                    _low += Apart;
                }
            }

            Free([.. all.Where(box => !_places.ContainsKey(box) && !_isNeeded.Contains(box))]);
            Free([.. all.Where(box => !_places.ContainsKey(box))]);
            return _places;
        }

        /// <summary>Puts boxes that no order leads to, all together: at the right what nobody needs any more, and before each what it needs.</summary>
        private void Free(List<string> last)
        {
            if (last.Count == 0)
            {
                return;
            }

            var columns = Before(last);
            columns.Insert(0, [.. last]);
            var (left, low) = (0f, _low);
            var rows = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var column in columns)
            {
                // Each beside what needs it, so that the wires cross less.
                column.Sort((a, b) => RowOf(a).CompareTo(RowOf(b)) is not 0 and var order ? order : string.CompareOrdinal(a, b));
                for (var i = 0; i < column.Count; i++)
                {
                    rows[column[i]] = i;
                }
            }

            foreach (var column in Enumerable.Reverse(columns))
            {
                var y = _low;
                foreach (var box in column)
                {
                    _places[box] = Rounded(left, y);
                    y += _shapes[box].Size.Y + Down;
                }

                low = Math.Max(low, y);
                left += column.Max(box => _shapes[box].Size.X) + Across;
            }

            _low = low + Apart;

            double RowOf(string box)
            {
                var needing = rows.Where(row => row.Key != box && _needs[row.Key].Contains(box)).Select(row => row.Value).ToList();
                return needing.Count == 0 ? rows.GetValueOrDefault(box, last.IndexOf(box)) : needing.Average();
            }
        }

        /// <summary>What boxes need, and what that needs, as columns from right to left: each is further left than everything that needs it.</summary>
        private List<List<string>> Before(IReadOnlyCollection<string> boxes)
        {
            var steps = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            var open = new Queue<(string Box, int Step)>(boxes.Select(box => (box, 0)));
            while (open.TryDequeue(out var next))
            {
                foreach (var one in _needs[next.Box].Where(one => !_places.ContainsKey(one) && !boxes.Contains(one)))
                {
                    var known = steps.TryGetValue(one, out var step);
                    // In a circle it would go on forever.
                    if (known && (step > next.Step || next.Step >= _needs.Count))
                    {
                        continue;
                    }

                    if (!known)
                    {
                        order.Add(one);
                    }

                    steps[one] = next.Step + 1;
                    open.Enqueue((one, next.Step + 1));
                }
            }

            return [.. order.GroupBy(box => steps[box]).OrderBy(column => column.Key).Select(column => column.ToList())];
        }

        /// <summary>Puts a box and all that comes after it. Gives how far down that goes.</summary>
        private float Line(string first, float left, float top)
        {
            var low = top;
            var open = new Stack<(string Box, float Left, float Top)>([(first, left, top)]);
            // Every way out begins below everything that the ways above it have needed.
            while (open.TryPop(out var next))
            {
                if (_places.ContainsKey(next.Box))
                {
                    continue;
                }

                var isFirstWay = next.Top <= top;
                var y = isFirstWay ? top : Math.Max(next.Top, low + Down);
                var (inside, bottom) = Values(next.Box, next.Left, y);
                low = Math.Max(low, bottom);
                var right = next.Left + inside + _shapes[next.Box].Size.X + Across;
                var ways = _after[next.Box].Where(box => !_places.ContainsKey(box)).Distinct().ToList();
                for (var i = ways.Count - 1; i >= 0; i--)
                {
                    open.Push((ways[i], right, i == 0 ? y : Math.Max(y, top) + 1));
                }
            }

            _low = Math.Max(_low, low);
            return low;
        }

        /// <summary>Puts a box and below it, to the left, what it needs. Gives how far it was moved to the right for that, and how far down all goes.</summary>
        private (float Inside, float Bottom) Values(string box, float left, float top)
        {
            var columns = Before([box]);
            // The nearest ones are right below the box, so only the others need space at its left.
            var widths = columns.Select(column => column.Max(one => _shapes[one].Size.X) + Across).ToList();
            var isActing = _acts.Contains(box);
            var inside = isActing ? widths.Skip(1).Sum() : widths.Sum();
            _places[box] = Rounded(left + inside, top);
            var bottom = top + _shapes[box].Size.Y;
            var right = left + inside + (isActing && widths.Count > 0 ? widths[0] - Across : -Across);
            for (var i = 0; i < columns.Count; i++)
            {
                var y = isActing ? top + _shapes[box].Size.Y + Down : top;
                foreach (var one in columns[i])
                {
                    var size = _shapes[one].Size;
                    _places[one] = Rounded(right - size.X, y);
                    y += size.Y + Down / 2;
                }

                bottom = Math.Max(bottom, y - Down / 2);
                right -= widths[i];
            }

            return (inside, bottom);
        }

        private static Vector2 Rounded(float x, float y)
        {
            return new Vector2(MathF.Round(x / 2) * 2, MathF.Round(y / 2) * 2);
        }
    }
}
