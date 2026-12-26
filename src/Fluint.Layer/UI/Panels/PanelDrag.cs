//
// PanelDrag.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>Something that is taken from one control to another, see <see cref="IPanelUi.Offer" />.</summary>
/// <param name="Kind">What sort of thing it is, so that a control knows whether it is for it: <see cref="File" />, or a word of your own.</param>
/// <param name="Value">Which one it is, in the words of that sort. For a file its path in the project.</param>
/// <param name="Label">What the person sees at the mouse.</param>
public sealed record PanelDrag(string Kind, string Value, string Label)
{
    /// <summary>The <see cref="Kind" /> of a file or folder of the project. The value is its path.</summary>
    public const string File = "file";

    /// <summary>The <see cref="Kind" /> of an object of the level that is open. The value is its id.</summary>
    public const string Item = "item";
}

/// <summary>Something is over a control, or was let go there.</summary>
/// <param name="Item">What it is.</param>
/// <param name="Position">Where, in points from the upper left corner of the control. Null when whoever dropped it did not say.</param>
public sealed record PanelDrop(PanelDrag Item, Vector2? Position);

/// <summary>What a control says about something that is held over it.</summary>
/// <param name="Text">What would happen, or why it cannot: "Place a copy of door". The person reads it at the mouse, and an agent when it is refused.</param>
/// <param name="IsRefused">Whether it cannot be dropped there.</param>
public sealed record DropAnswer(string Text, bool IsRefused = false);
