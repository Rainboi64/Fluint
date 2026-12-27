//
// KeptPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Start;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A small notice at the top about unsaved work that a crash has left behind, for somebody who has not seen the start screen. Everything goes on below it.</summary>
public sealed class KeptPanel(ModulePacket packet, ILocalizationManager texts) : MapPanel(packet, texts), IPanelOverlay
{
    public const string PanelId = "kept";

    public override string Id => PanelId;

    public override string Title => Text("kept.title", "Unsaved work");

    public bool IsOpen => Window is { Start: { IsOpen: false, Kept.Notice: not null } } window && window.Controller.State is { Stage: null, IsGuided: false };

    public OverlayPlace Place => new(OverlayEdge.Top, 12, 0) { Mark = ThemeColor.Pending };

    public void Open()
    {
        // It is there when there is something to decide.
    }

    public void Close()
    {
        Window?.Start.Kept.PutOff();
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var kept = window.Start.Kept;
        if (kept.Notice is not { } offer)
        {
            return;
        }

        using (ui.Line())
        {
            ui.Text(Text("kept.offer", "Unsaved work: {0}, {1}", kept.TitleOf(offer), kept.TimeOf(offer)));
            if (ui.Link("open", Text("kept.open", "Open"), hint: kept.HintOf(offer)))
            {
                window.Files.Try(() => kept.Open(offer));
                return;
            }

            using (ui.PersonOnly())
            {
                if (ui.Link("throw", Text("kept.throw", "Throw away"), ThemeColor.Muted))
                {
                    window.Files.Try(() => kept.ThrowAway(offer));
                    return;
                }
            }

            if (ui.Link("later", Text("kept.later", "Not now"), ThemeColor.Muted, Text("kept.later.hint", "Fluint asks again when it is started the next time")))
            {
                kept.PutOff();
            }
        }
    }
}
