//
// PanelLayout.Glimpse.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What is on the screen only for now.</summary>
public sealed partial class PanelLayout
{
    public PanelGlimpse Glimpse
    {
        get;
        set;
    } = PanelGlimpse.None;

    public bool IsInFront(string panel)
    {
        return !(Glimpse.OnlyViews && !IsView(panel)) && PanelTree.TabsOf(Arrangement, panel) is { } tabs && PanelTree.FrontOf(tabs) == panel;
    }

    /// <summary>What the screen shows instead of an arrangement.</summary>
    internal PanelArrangement Seen(PanelArrangement all)
    {
        var seen = Glimpse.OnlyViews ? PanelTree.Only(all, IsView) : all;
        if (Glimpse.OnlyViews && seen.Main == null)
        {
            seen = all; // An empty window helps nobody.
        }

        if (Glimpse.Tall is { } tall)
        {
            seen = PanelTree.Tall(seen, tall, IsView);
        }

        return Glimpse.Panel is not { } panel || !CanOpen(panel) ? seen
            : PanelTree.Front(seen.Has(panel) ? seen : PanelTree.With(seen, panel, PanelTree.SpotOf(all, panel) ?? SpotFor(panel)), panel);
    }

    // A real change is meant to be seen.
    private void EndOnlyViews()
    {
        Glimpse = Glimpse with { OnlyViews = false };
    }
}
