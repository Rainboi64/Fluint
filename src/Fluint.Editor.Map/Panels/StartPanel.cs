//
// StartPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Editor.Map.Start;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>The start screen: begin something new, go on with what was open last, or play with a sample. See <see cref="StartScreen" />.</summary>
public sealed class StartPanel(ModulePacket packet, ILocalizationManager texts) : MapPanel(packet, texts), IPanelOverlay
{
    public const string PanelId = "start";

    /// <summary>How wide the column at the left is, what is between it and the samples, and a sample in a small and in a large window.</summary>
    private const float Column = 270, Between = 50, Smallest = 300, Largest = 400;

    /// <summary>What stays free at both sides of the window at least.</summary>
    private const float Edges = 48;

    /// <summary>What the lines above and below the samples need.</summary>
    private const float Lines = 110;

    public override string Id => PanelId;

    public override string Title => Text("start.title", "Start screen");

    public bool IsOpen => Window is { Start.IsOpen: true };

    public OverlayPlace Place
    {
        get
        {
            var (count, across, tile) = (Window?.Start.Samples.Count ?? 0, Window?.Start.Across ?? 1, Tile);
            var rows = (count + across - 1) / across;
            return new OverlayPlace(OverlayEdge.Top, MapWindow.LineHeight + 1, Column + Between + across * tile * 1.1f) { Fills = true, Height = Lines + rows * HeightOf(tile) };
        }
    }

    // As large as two rows of samples can be without scrolling, when there is room for that beside each other too.
    private float Tile
    {
        get
        {
            var (room, across) = (Window?.Start.Room ?? default, Window?.Start.Across ?? 1);
            var tile = Math.Min((room.Y - MapWindow.LineHeight - Lines) / 2 / HeightOf(1), (room.X - Edges - Column - Between) / across / 1.02f);
            return Math.Clamp(tile, Smallest, Largest);
        }
    }

    /// <summary>How many samples stand beside each other: two, or three when there are more than four and the window is wide enough.</summary>
    internal static int AcrossOf(int count, float width)
    {
        return Math.Clamp((int)((width - Edges - Column - Between) / (Smallest * 1.02f)), 1, count > 4 ? 3 : 2);
    }

    public void Open()
    {
        Window?.Start.Show();
    }

    public void Close()
    {
        Window?.Start.Hide();
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var start = window.Start;
        string? wanted = null;
        ui.Side("parts", Column, Samples, Mine, true);
        if (wanted != null)
        {
            start.Do(wanted);
        }

        return;

        void Mine()
        {
            ui.Title("Fluint");
            Kept();
            Row(StartScreen.New, Text("start.new", "New level"), Icons.Add, start.NameOf(MapKeys.StartNew));
            using (ui.PersonOnly())
            {
                Row(StartScreen.Choose, Text("start.open", "Open..."), Icons.Group, start.NameOf(MapKeys.StartOpen));
            }

            foreach (var (id, title) in start.Invitations)
            {
                Row(id, title, Icons.Block, "");
            }

            if (start.Last.Count > 0)
            {
                ui.Heading(Text("start.last", "Last opened"));
            }

            foreach (var entry in start.Last)
            {
                Row(entry.Id, entry.Title, Icons.Block, Day(entry.Changed), entry);
            }

            if (start.Problem is { } problem)
            {
                ui.Text(problem, ThemeColor.Problem);
            }
        }

        void Kept()
        {
            var kept = start.Kept;
            if (kept.Shown.Count + kept.ThrownAway.Count == 0)
            {
                return;
            }

            ui.Heading(Text("kept.title", "Unsaved work"));
            foreach (var offer in kept.Shown)
            {
                using var _ = ui.Card();
                var id = KeptOffers.IdOf(offer);
                if (ui.Row(id, kept.TitleOf(offer), selected: start.Chosen == id, hint: kept.HintOf(offer), look: new RowLook(Icons.Block, ThemeColor.Pending) { End = kept.TimeOf(offer), IsRoomy = true }) is RowAction.Select or RowAction.Activate)
                {
                    wanted = id;
                }

                using (ui.Line())
                {
                    if (ui.Link($"{id}.open", Text("kept.open", "Open")))
                    {
                        wanted = id;
                    }

                    using (ui.PersonOnly())
                    {
                        if (ui.Link($"{id}.throw", Text("kept.throw", "Throw away"), ThemeColor.Muted))
                        {
                            window.Files.Try(() => kept.ThrowAway(offer));
                        }
                    }
                }
            }

            if (kept.More > 0)
            {
                ui.Text(Text("kept.more", "{0} more after these", kept.More), ThemeColor.Muted);
            }

            foreach (var offer in kept.ThrownAway)
            {
                using (ui.Line())
                {
                    ui.Text(Text("kept.is_thrown", "{0}, thrown away", kept.TitleOf(offer)), ThemeColor.Muted);
                    if (ui.Link($"{KeptOffers.IdOf(offer)}.back", Text("kept.back", "Bring back"), hint: Text("kept.back.hint", "It is deleted when Fluint is closed")))
                    {
                        window.Files.Try(() => kept.BringBack(offer));
                    }
                }
            }
        }

        void Samples()
        {
            var samples = start.Samples;
            if (samples.Count == 0)
            {
                return;
            }

            ui.Text(Text("start.samples", "Play with one of these. Each opens as a copy."), ThemeColor.Muted);
            ui.List("samples", samples.Count, i =>
            {
                var sample = samples[i];
                if (ui.Row(sample.Id, sample.Title, selected: start.Chosen == sample.Id, look: new RowLook(Icons.Block) { Picture = PictureOf(sample) }) is RowAction.Select or RowAction.Activate)
                {
                    wanted = sample.Id;
                }
            }, tile: Tile);
        }

        void Row(string id, string label, PanelIcon icon, string end, StartEntry? entry = null)
        {
            var look = new RowLook(icon, IsFaded: entry?.Problem != null) { End = end, IsRoomy = true, Note = entry?.Where, HasPicture = entry != null, Picture = entry == null ? null : PictureOf(entry) };
            if (ui.Row(id, label, selected: start.Chosen == id, hint: entry?.Problem ?? entry?.Hint, look: look) is RowAction.Select or RowAction.Activate)
            {
                wanted = id;
            }
        }

        // An agent reads words, and asking for a picture would only make somebody read it.
        Layer.Graphics.API.TextureView? PictureOf(StartEntry entry)
        {
            return CommandContext.Current == null ? start.Door.PictureOf(entry) : null;
        }
    }

    // The picture and the name below it, about.
    private static float HeightOf(float tile)
    {
        return tile * 0.79f;
    }

    // As one would say it. The hour does not matter for finding something again.
    private string Day(DateTime? time)
    {
        if (time is not { } at)
        {
            return "";
        }

        var day = DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime().Date;
        return (DateTime.Today - day).Days switch
        {
            <= 0 => Text("start.today", "today"),
            1 => Text("start.yesterday", "yesterday"),
            < 7 => Text($"start.day.{(int)day.DayOfWeek}", day.DayOfWeek.ToString()),
            _ => day.ToString(day.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture)
        };
    }
}
