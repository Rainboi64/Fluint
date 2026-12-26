//
// Marks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Showings;

/// <summary>What is drawn over the window during a showing: the keys, the pointer with a name, and in the turn of the person the place where they go on.</summary>
public sealed class Marks(IShowings showings, ILocalizationManager? texts = null) : IPanelOverlay
{
    private const float KeyHeight = 40, KeysAt = 78, Ring = 26;

    // The upper left corner is where it points.
    private static readonly Vector2[] Arrow = [new(0, 0), new(0, 18), new(4.8f, 13.8f), new(12.6f, 13)];

    private readonly long _began = Environment.TickCount64;

    private Player? Player => showings as Player;

    public string Id => "showings.marks";

    public string Title => texts.Text("marks", "Keys and pointer of a showing");

    public bool IsOpen => Player?.Now is { Phase: not ShowingPhase.Offered };

    public OverlayPlace Place
    {
        get;
    } = new(OverlayEdge.Top, 0, 0) { Covers = true, LetsThrough = true };

    public void Open()
    {
    }

    public void Close()
    {
    }

    public void Draw(IPanelUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (Player is not { } player)
        {
            return;
        }

        if (Fluint.Layer.Commands.CommandContext.Current == null)
        {
            player.Follow(); // Drawn once per frame. An agent that reads it changes nothing.
        }

        ui.Canvas("marks", 0, canvas => Draw(canvas, player), texts.Text("marks", "Keys and pointer of a showing"));
    }

    private void Draw(ICanvas canvas, Player player)
    {
        var middle = new Vector2(canvas.Size.X / 2, KeysAt);
        if (player.Hand is { } hand)
        {
            canvas.Keys(middle, [.. hand.Shown.Select((name, index) => (name, index < hand.Played - 1 || (index < hand.Played && !hand.IsKeyDown) ? KeyLook.Now
                : index < hand.Played ? KeyLook.Down : KeyLook.Plain))], KeyHeight);
            Pointer(canvas, hand.Pointer - canvas.Position, hand.IsPressed, player.Name ?? "Fluint");
            return;
        }

        canvas.Keys(middle, [.. player.TurnKeys.Select(name => (name, KeyLook.Now))], KeyHeight);
        if (player.Place is not { } at)
        {
            return;
        }

        at -= canvas.Position;
        CanvasColor color = ThemeColor.Accent;
        if (player.PlaceTo is { } to)
        {
            Way(canvas, at, to - canvas.Position, color);
        }

        // One wave after the other, so that the eye finds it.
        var part = (Environment.TickCount64 - _began) % 1100 / 1100f;
        Circle(canvas, at, 6 + part * Ring, color with { Opacity = 1 - part }, 2);
        canvas.Handle(at, color, false, true);
    }

    private static void Pointer(ICanvas canvas, Vector2 at, bool isPressed, string name)
    {
        if (isPressed)
        {
            Circle(canvas, at, 13, ThemeColor.Accent, 2);
        }

        Vector2[] around = [.. Arrow.Select(point => at + point * 1.25f + new Vector2(0.8f, 1.5f))];
        CanvasColor shadow = ThemeColor.Backdrop;
        Shape(canvas, around, shadow with { Opacity = 0.7f });
        Shape(canvas, [.. Arrow.Select(point => at + point * 1.15f)], ThemeColor.Accent);
        canvas.Label(at + new Vector2(24 + canvas.WidthOf(name) / 2, 27), name, ThemeColor.AccentHover);
    }

    // It has a dent, so it is drawn in two parts.
    private static void Shape(ICanvas canvas, Vector2[] arrow, CanvasColor color)
    {
        canvas.Triangle(arrow[0], arrow[2], arrow[1], color);
        canvas.Triangle(arrow[0], arrow[3], arrow[2], color);
    }

    private static void Circle(ICanvas canvas, Vector2 middle, float radius, CanvasColor color, float width)
    {
        const int parts = 32;
        var before = middle + new Vector2(radius, 0);
        for (var i = 1; i <= parts; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / parts);
            var next = middle + new Vector2(cos, sin) * radius;
            canvas.Line(before, next, color, width);
            before = next;
        }
    }

    // A line of short pieces to where a drag ends.
    private static void Way(ICanvas canvas, Vector2 from, Vector2 to, CanvasColor color)
    {
        var length = Vector2.Distance(from, to);
        var way = (to - from) / MathF.Max(length, 1);
        for (var at = 10f; at < length - 8; at += 10)
        {
            canvas.Line(from + way * at, from + way * MathF.Min(at + 5, length), color with { Opacity = 0.7f }, 2);
        }

        Circle(canvas, to, 5, color, 2);
    }
}
