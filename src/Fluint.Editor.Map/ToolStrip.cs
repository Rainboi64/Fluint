//
// ToolStrip.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     Tools that belong together, see <see cref="ToolGroup" />, with their names at the left side of a view: the first 3D view on the screen, or else the first view.
///     Tools without a group are in the menu and on the wheel.
/// </summary>
/// <remarks>Always in the same view, because what follows the mouse from view to view is hard to hit. Agents take tools with a command.</remarks>
public sealed class ToolStrip : IMapOverlay
{
    // The name of the view is above it.
    private const float Size = 24, Left = 8, Top = 40, Bottom = 64, Gap = 6, Picture = 16, TextSize = 12;

    // The width of a column, which has to fit the longest name. Known after the first picture.
    private float _width = 80;
    private string? _view;
    private string? _pressed;

    public void Update(IMapContext context)
    {
        // Decided before the views are drawn: while they are, the list of them only has those that came first.
        _view = context.State.Panes.Keys.Where(view => !context.IsFinished(view)).OrderBy(view => context.State.DirectionOf(view) != LevelView.Perspective).ThenBy(view => view.Length)
            .ThenBy(view => view, StringComparer.Ordinal).FirstOrDefault();
    }

    private List<(IMapTool Tool, Vector2 From)> PlacesIn(IMapContext context, Vector2 size)
    {
        var places = new List<(IMapTool, Vector2)>();
        if (context is not MapController map)
        {
            return places;
        }

        var at = new Vector2(Left, Top);
        foreach (var group in map.Tools.Where(tool => tool.Group != null).GroupBy(tool => tool.Group!.Id))
        {
            foreach (var tool in group)
            {
                if (at.Y + Size > size.Y - Bottom && at.Y > Top)
                {
                    at = new Vector2(at.X + _width, Top); // A low view gets another column.
                }

                places.Add((tool, at));
                at.Y += Size;
            }

            at.Y += Gap;
        }

        // In a very small view they would be all there is.
        return at.X + _width > size.X / 2 ? [] : places;
    }

    private IMapTool? At(List<(IMapTool Tool, Vector2 From)> places, Vector2 point)
    {
        return places.Find(place => point.X >= place.From.X && point.Y >= place.From.Y && point.X < place.From.X + _width && point.Y < place.From.Y + Size).Tool;
    }

    private IMapTool? At(IMapContext context, Vector2 point)
    {
        return context.View.Id == _view ? At(PlacesIn(context, context.View.Size), point) : null;
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return At(context, point) != null;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        _pressed = At(context, point)?.Id;
    }

    public void Release(IMapContext context, Vector2 point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (context is MapController map && At(context, point) is { } tool && tool.Id == pressed)
        {
            // The same once more puts it down again.
            map.Choose(tool == map.ActiveTool && map.Tools is [var usual, ..] ? usual : tool);
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (painter.View.Id != _view || context is not MapController map)
        {
            return;
        }

        _width = map.Tools.Where(tool => tool.Group != null).Select(tool => painter.WidthOf(tool.Title, TextSize)).DefaultIfEmpty().Max() + Picture + 20;
        if (PlacesIn(context, painter.View.Size) is not { Count: > 0 } places)
        {
            return;
        }

        foreach (var column in places.GroupBy(place => (place.From.X, place.Tool.Group!.Id)))
        {
            painter.Fill(column.First().From, column.Last().From + new Vector2(_width, Size), ThemeColor.Raised, 0.92f, 4);
        }

        var hot = painter.Pointer is { } pointer ? At(places, pointer) : null;
        foreach (var (tool, from) in places)
        {
            var isChosen = tool == map.ActiveTool;
            if (tool == hot || isChosen)
            {
                painter.Fill(from, from + new Vector2(_width, Size), ThemeColor.Hover, 1, 4);
            }

            var color = isChosen ? ThemeColor.Accent : tool == hot ? ThemeColor.Text : ThemeColor.Muted;
            if (tool.Icon is { } icon)
            {
                Draw(painter, icon, from + new Vector2(6, (Size - Picture) / 2), Picture, color);
            }

            painter.Text(from + new Vector2(Picture + 12, 5), tool.Title, color, TextSize);
        }

        if (hot != null)
        {
            Explain(map, painter, hot, new Vector2(places.Max(place => place.From.X) + _width + 8, places.First(place => place.Tool == hot).From.Y));
        }
    }

    // What it does, and the key when there is one.
    private static void Explain(MapController map, IMapPainter painter, IMapTool tool, Vector2 at)
    {
        var about = tool.About ?? tool.Title;
        var action = tool.Group is { } group && map.Actions.LastOf(group) == tool && map.Keys.NameOf(MapKeys.GroupAction(group.Id)).Length > 0 ? MapKeys.GroupAction(group.Id) : MapKeys.ToolAction(tool.Id);
        var (width, key) = (painter.WidthOf(about, TextSize), map.Keys.NameOf(action));
        painter.Fill(at, at + new Vector2(width + (key.Length > 0 ? painter.WidthOf(key, TextSize) + 12 : 0) + 18, Size), ThemeColor.Raised, 0.96f, 4);
        painter.Text(at + new Vector2(9, 5), about, ThemeColor.Text, TextSize);
        painter.Text(at + new Vector2(21 + width, 5), key, ThemeColor.Muted, TextSize);
    }

    private static void Draw(ICanvas canvas, PanelIcon icon, Vector2 from, float size, ThemeColor color)
    {
        foreach (var line in icon.Lines)
        {
            for (var i = 1; i < line.Count; i++)
            {
                canvas.Line(from + line[i - 1] * size, from + line[i] * size, color, icon.LineWidth ?? 1.3f);
            }
        }

        foreach (var area in icon.Areas)
        {
            canvas.Area([.. area.Select(point => from + point * size)], color);
        }
    }
}
