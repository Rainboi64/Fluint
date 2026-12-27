//
// Line.cs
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

/// <summary>The plate at the bottom during a showing: the keys, one sentence for the step below them, and what the person can do.</summary>
public sealed class Line(IShowings showings, ILocalizationManager? texts = null) : IPanelOverlay
{
    private const float KeyHeight = 38, Margin = 4;

    private Player? Player => showings as Player;

    public string Id => "showings.line";

    public string Title => texts.Text("line", "What is shown now");

    public bool IsOpen => Player is { } player && (player.Now ?? (object?)player.Problem ?? player.Next) != null;

    public OverlayPlace Place
    {
        get
        {
            var (now, problem) = (Player?.Now, Player?.Problem);
            return new OverlayPlace(OverlayEdge.Bottom, 18, HasKeys(now) ? 640 : 0)
            {
                Mark = HasKeys(now) ? null : problem != null ? ThemeColor.Problem : now?.Phase == ShowingPhase.Done ? ThemeColor.Pending : ThemeColor.Accent,
                Fades = now == null ? TimeSpan.FromSeconds(10) : null, News = $"{now?.Showing.Id} {now?.Phase} {now?.Step} {Player?.Says} {problem} {Player?.Next}"
            };
        }
    }

    public void Open()
    {
    }

    public void Close()
    {
        if (Player is { Now: null } player)
        {
            player.End(); // Only the words go.
        }
    }

    public void Draw(IPanelUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (Player is not { } player)
        {
            return;
        }

        if (HasKeys(player.Now))
        {
            ui.Canvas("keys", KeyHeight + Margin * 2, canvas => Draw(canvas, player), string.Join(' ', player.Keys.Select(key => key.Name)));
        }

        using (ui.PersonOnly())
        using (ui.Line())
        {
            if (player is { Now: null, Problem: { } problem })
            {
                ui.Text(problem, ThemeColor.Problem);
            }
            else if (player.Now is { } now)
            {
                Draw(ui, player, now);
            }
            else if (player.Next is { } next)
            {
                ui.Text(next);
            }
        }
    }

    // Also while there are none for a moment, so that nothing jumps.
    private static bool HasKeys(ShowingState? now)
    {
        return now is { Phase: ShowingPhase.Playing or ShowingPhase.Turn or ShowingPhase.Building };
    }

    private static void Draw(ICanvas canvas, Player player)
    {
        const float gap = KeyHeight * 0.2f, between = KeyHeight * 0.6f;
        var at = new Vector2(0, Margin);
        foreach (var key in player.Keys)
        {
            at.X += key.Begins ? between : 0;
            var size = new Vector2(canvas.WidthOfKey(key.Name, KeyHeight), KeyHeight);
            canvas.Key(at, size, key.Name, key.Look);
            at.X += size.X + gap;
        }
    }

    private void Draw(IPanelUi ui, Player player, ShowingState now)
    {
        switch (now.Phase)
        {
            case ShowingPhase.Offered:
                ui.Text(texts.Text("offer", "{0} can show you: {1}", player.Name ?? "Fluint", now.Showing.Title));
                if (ui.Link("yes", texts.Text("show", "Show me")))
                {
                    player.Accept();
                }
                else if (ui.Link("no", texts.Text("no", "No"), ThemeColor.Muted))
                {
                    player.End();
                }

                break;
            case ShowingPhase.Playing:
                ui.Text(now.Showing.Steps[now.Step].Says);
                // Any click and any key does it. This says so.
                if ((now.Step < now.Showing.Steps.Count - 1 || player.Hand is not { HasPlayed: true }) && ui.Link("stop", texts.Text("stop", "Stop"), ThemeColor.Muted, texts.Text("stop.hint", "Any key or click stops it")))
                {
                    player.End();
                }

                break;
            case ShowingPhase.Turn:
                ui.Text(texts.Text("turn", "Your turn. {0}", string.Join(' ', player.Turn.Select(step => step.Says))));
                if (player.Hand == null && ui.Link("do", texts.Text("do", "Do it for me")))
                {
                    player.DoIt();
                    return;
                }

                Ends(ui, player);
                break;
            case ShowingPhase.Building:
                ui.Text($"{now.Step + 1}/{now.Showing.Steps.Count}", ThemeColor.Muted);
                if (player.Problem is { } wrong)
                {
                    ui.Text(wrong, ThemeColor.Problem);
                }
                else
                {
                    ui.Text(player.Says ?? (player.HasFailed ? texts.Text("tried", "That did not work here.") + " " : "") + now.Showing.Steps[now.Step].Says);
                }

                if (player.Hand != null)
                {
                    if (ui.Link("stop", texts.Text("stop", "Stop"), ThemeColor.Muted, texts.Text("stop.hint", "Any key or click stops it")))
                    {
                        player.End();
                    }

                    break;
                }

                if (player.CanHelp && ui.Link("do", texts.Text("do", "Do it for me")))
                {
                    player.DoIt();
                }
                else if (player.CanHelp && ui.Link("show", texts.Text("show", "Show me")))
                {
                    player.ShowStep();
                }
                else if (ui.Link("leave", texts.Text("leave", "Leave"), ThemeColor.Muted, texts.Text("leave.hint", "What you have built stays")))
                {
                    player.Leave();
                }

                break;
            case ShowingPhase.Done when now.Showing.IsBuild:
                ui.Text(now.Showing.Then ?? texts.Text("done", "That is it."));
                if (ui.Link("keep", texts.Text("keep", "Keep building")))
                {
                    player.Leave();
                }
                else if (ui.Link("samples", texts.Text("samples", "See the samples"), ThemeColor.Muted))
                {
                    player.SeeSamples();
                }

                break;
            default:
                ui.Text(player.HasTried ? texts.Text("done", "That is it.") : texts.Text("over", "That was it."));
                Ends(ui, player);
                break;
        }
    }

    private void Ends(IPanelUi ui, Player player)
    {
        if (ui.Link("again", texts.Text("again", "Show me again")))
        {
            player.Again();
        }
        else if (ui.Link("back", player.HasLevel ? texts.Text("back", "Back to my level") : texts.Text("back.start", "Back")))
        {
            player.End();
        }
    }
}
