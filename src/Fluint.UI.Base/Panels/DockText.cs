//
// DockText.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>Turns an arrangement of panels into the text in which ImGui keeps docked windows, and back.</summary>
/// <remarks>
///     ImGui has functions to build a layout, but only internal ones, and none of them can say which tab comes first. It reads
///     and writes this text since docking exists, so that is the way that keeps working with the next version.
/// </remarks>
internal sealed partial class DockText
{
    /// <summary>The id of the space that all docked panels are in.</summary>
    public const uint Space = 0x0F100000;

    private const string Prefix = "###panel/";

    // ImGui marks the front tab with a hash of its name.
    private readonly HashFunction _hash = Marshal.GetDelegateForFunctionPointer<HashFunction>(
        NativeLibrary.GetExport(NativeLibrary.Load("cimgui", typeof(ImGui).Assembly, null), "igImHashStr"));

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint HashFunction(byte[] text, nuint length, uint seed);

    /// <summary>What ImGui has to call the window of a panel. Everything before ### can change without it being another window.</summary>
    public static string WindowOf(string panel, string title)
    {
        return $"{title.Replace("##", "# #")}{Prefix}{panel}";
    }

    /// <param name="all">The arrangement.</param>
    /// <param name="position">The corner of the space for panels, in window points.</param>
    /// <param name="size">Its size.</param>
    /// <param name="border">How wide the line between two parts is.</param>
    public string Write(PanelArrangement all, Vector2 position, Vector2 size, float border)
    {
        var (windows, nodes, next) = (new StringBuilder(), new StringBuilder(), Space);
        var main = all.Main ?? new PanelTabs([]);
        var largest = Largest(main, size).Tabs;
        Node(main, position, size, $"DockSpace ID=0x{Space:X8} Pos={Two(position)} Size={Two(size)}", 0);
        foreach (var window in all.Floating)
        {
            var (at, extent) = (position + new Vector2(window.X, window.Y), new Vector2(window.Width, window.Height));
            if (window.Area is PanelTabs { Panels: [var only] })
            {
                windows.Append(CultureInfo.InvariantCulture, $"[Window][{Prefix}{only}]\nPos={Two(at)}\nSize={Two(extent)}\nCollapsed=0\n\n");
                continue;
            }

            Node(window.Area, at, extent, $"DockNode ID=0x{++next:X8} Pos={Two(at)} Size={Two(extent)}", 0);
        }

        return $"{windows}[Docking][Data]\n{nodes}\n";

        void Node(PanelArea area, Vector2 at, Vector2 extent, string head, int depth)
        {
            var id = next;
            nodes.Append(' ', depth * 2).Append(head);
            if (area is PanelTabs tabs)
            {
                // Exactly one part is the center: it gives and takes the space when the window gets another size.
                nodes.Append(ReferenceEquals(tabs, largest) ? " CentralNode=1" : "");
                nodes.Append(CultureInfo.InvariantCulture, $" Selected=0x{(tabs.Panels.Count > 0 ? TabOf(PanelTree.FrontOf(tabs)) : 0):X8}\n");
                for (var i = 0; i < tabs.Panels.Count; i++)
                {
                    windows.Append(CultureInfo.InvariantCulture, $"[Window][{Prefix}{tabs.Panels[i]}]\nPos={Two(at)}\nSize={Two(extent)}\n");
                    windows.Append(CultureInfo.InvariantCulture, $"Collapsed=0\nDockId=0x{id:X8},{i}\n\n");
                }

                return;
            }

            var split = (PanelSplit)area;
            nodes.Append(split.Direction == PanelDirection.Across ? " Split=X\n" : " Split=Y\n");
            var axis = split.Direction == PanelDirection.Across ? 0 : 1;
            var (first, second, offset) = (extent, extent, Vector2.Zero);
            first[axis] = MathF.Round((extent[axis] - border) * split.Share);
            second[axis] = extent[axis] - border - first[axis];
            offset[axis] = first[axis] + border;
            Node(split.First, at, first, $"DockNode ID=0x{++next:X8} Parent=0x{id:X8} SizeRef={Two(first)}", depth + 1);
            Node(split.Second, at + offset, second, $"DockNode ID=0x{++next:X8} Parent=0x{id:X8} SizeRef={Two(second)}", depth + 1);
        }
    }

    /// <summary>What ImGui has made of it by now.</summary>
    /// <param name="text">From ImGui.</param>
    /// <param name="panels">Those that are on the screen. ImGui also remembers all others.</param>
    /// <param name="position">The corner of the space for panels.</param>
    /// <param name="hasHole">Whether there is a docked part without any panel, which nobody can want.</param>
    public PanelArrangement Read(string text, IReadOnlyCollection<string> panels, Vector2 position, out bool hasHole)
    {
        var windows = new Dictionary<string, (Vector2 At, Vector2 Size, uint Node, int Order)>();
        var nodes = new List<Match>();
        string? panel = null;
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith('['))
            {
                const string start = $"[Window][{Prefix}";
                panel = line.StartsWith(start, StringComparison.Ordinal) ? line[start.Length..].TrimEnd(']', '\r') : null;
                if (panel == null || !panels.Contains(panel))
                {
                    panel = null;
                    continue;
                }

                windows[panel] = default;
            }
            else if (panel != null && line.Split('=', 2) is [var name, var value])
            {
                var window = windows[panel];
                windows[panel] = name switch
                {
                    "Pos" => window with { At = Two(value) },
                    "Size" => window with { Size = Two(value) },
                    "DockId" when value.Split(',') is [var node, .. var order] => window with
                    {
                        Node = Convert.ToUInt32(node.Trim(), 16), Order = order.Length > 0 ? int.Parse(order[0], CultureInfo.InvariantCulture) : 0
                    },
                    _ => window
                };
            }
            else if (NodeLine().Match(line) is { Success: true } match)
            {
                nodes.Add(match);
            }
        }

        var isHoled = false;
        var children = nodes.Where(node => node.Groups["parent"].Success).ToLookup(node => Id(node, "parent"));
        var main = nodes.FirstOrDefault(node => Id(node, "id") == Space) is { } space ? Area(space) : null;
        var floating = new List<PanelFloating>();
        foreach (var node in nodes.Where(node => !node.Groups["parent"].Success && Id(node, "id") != Space))
        {
            if (Area(node) is { } area)
            {
                Add(area, Two(node.Groups["pos"].Value), Two(node.Groups["size"].Value));
            }
        }

        var known = nodes.Select(node => Id(node, "id")).ToHashSet();
        foreach (var (id, window) in windows.Where(window => !known.Contains(window.Value.Node)))
        {
            Add(new PanelTabs([id]), window.At, window.Size);
        }

        hasHole = isHoled;
        return new PanelArrangement(main) { Floating = floating };

        void Add(PanelArea area, Vector2 at, Vector2 size)
        {
            floating.Add(new PanelFloating(area, at.X - position.X, at.Y - position.Y, size.X, size.Y));
        }

        PanelArea? Area(Match node)
        {
            var id = Id(node, "id");
            if (children[id].ToList() is not [var one, var two])
            {
                string[] tabs = [.. windows.Where(window => window.Value.Node == id).OrderBy(window => window.Value.Order).Select(window => window.Key)];
                isHoled |= tabs.Length == 0;
                return tabs.Length == 0 ? null
                    : new PanelTabs(tabs, tabs.FirstOrDefault(tab => node.Groups["front"].Success && TabOf(tab) == Id(node, "front")));
            }

            var (first, second) = (Area(one), Area(two));
            if (first == null || second == null)
            {
                return first ?? second;
            }

            var isAcross = node.Groups["split"].Value == "X";
            var (a, b) = (Two(one.Groups["ref"].Value)[isAcross ? 0 : 1], Two(two.Groups["ref"].Value)[isAcross ? 0 : 1]);
            return new PanelSplit(isAcross ? PanelDirection.Across : PanelDirection.Down, PanelTree.Limit(a + b > 0 ? a / (a + b) : 0.5f), first, second);
        }
    }

    private uint TabOf(string panel)
    {
        return Hash("#TAB", Hash(Prefix + panel, 0));

        uint Hash(string text, uint seed)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            return _hash(bytes, (nuint)bytes.Length, seed);
        }
    }

    private static (PanelTabs? Tabs, float Space) Largest(PanelArea area, Vector2 size)
    {
        if (area is PanelTabs tabs)
        {
            return (tabs, size.X * size.Y);
        }

        var split = (PanelSplit)area;
        var part = split.Direction == PanelDirection.Across ? new Vector2(split.Share, 1) : new Vector2(1, split.Share);
        var rest = split.Direction == PanelDirection.Across ? new Vector2(1 - split.Share, 1) : new Vector2(1, 1 - split.Share);
        var (first, second) = (Largest(split.First, size * part), Largest(split.Second, size * rest));
        // A little larger is not enough, so that rounding does not decide between two equal ones.
        return second.Space > first.Space * 1.01f ? second : first;
    }

    private static uint Id(Match node, string group)
    {
        return Convert.ToUInt32(node.Groups[group].Value, 16);
    }

    private static string Two(Vector2 value)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(value.X):0},{MathF.Round(value.Y):0}");
    }

    private static Vector2 Two(string text)
    {
        return text.Split(',') is [var x, var y] ? new Vector2(float.Parse(x, CultureInfo.InvariantCulture), float.Parse(y, CultureInfo.InvariantCulture)) : default;
    }

    [GeneratedRegex(@"^\s*Dock(Node|Space)\s+ID=(?<id>0x[0-9A-Fa-f]+)(\s+Window=0x[0-9A-Fa-f]+)?(\s+Parent=(?<parent>0x[0-9A-Fa-f]+))?(\s+Pos=(?<pos>[-\d]+,[-\d]+))?(\s+Size=(?<size>[-\d]+,[-\d]+))?(\s+SizeRef=(?<ref>[-\d]+,[-\d]+))?(\s+Split=(?<split>[XY]))?.*?(Selected=(?<front>0x[0-9A-Fa-f]+))?\s*$")]
    private static partial Regex NodeLine();
}
