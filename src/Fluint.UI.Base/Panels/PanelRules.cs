//
// PanelRules.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What is the same whether a panel is drawn or read: ids, labels, limits, and who may use what.</summary>
/// <param name="panel">The id of the copy that is shown.</param>
/// <param name="language">For labels that are not given.</param>
/// <param name="layout">Asked when the panel wants to know its state or note. It is null in a program that arranges no panels.</param>
internal abstract class PanelRules(string panel, ILocalizationManager language, Func<IPanelLayout?> layout)
{
    /// <summary>The longest text a field takes.</summary>
    protected const int LongestText = 1000;

    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    // All copies of a panel say the same, so there is one translation.
    private readonly string _texts = PanelId.PanelOf(panel);
    private int _disabled;
    private int _personOnly;

    public string Panel => panel;

    public JsonElement? State => layout()?.StateOf(panel);

    public JsonElement? Note
    {
        get => layout()?.NoteOf(panel);
        set => layout()?.Note(panel, value);
    }

    protected bool IsEnabled => _disabled == 0;

    protected bool IsPersonOnly => _personOnly > 0;

    /// <summary>How many columns there are, or 0 outside of columns.</summary>
    protected int ColumnCount
    {
        get;
        private set;
    }

    /// <summary>Whether things stand side by side, each as wide as it needs.</summary>
    protected bool IsLine
    {
        get;
        private set;
    }

    /// <summary>The kind of the control that was shown last, when it can take part in dragging.</summary>
    protected PanelControlKind? Last
    {
        get;
        set;
    }

    public virtual IDisposable Line()
    {
        if (ColumnCount > 0 || IsLine)
        {
            throw new PanelException("A line cannot be inside columns or another line.");
        }

        IsLine = true;
        return new Scope(() => IsLine = false);
    }

    public IDisposable Disabled(bool when = true)
    {
        var step = when ? 1 : 0;
        _disabled += step;
        return new Scope(() => _disabled -= step);
    }

    public IDisposable PersonOnly()
    {
        _personOnly++;
        return new Scope(() => _personOnly--);
    }

    public IDisposable Columns(int count)
    {
        return Columns(Enumerable.Repeat(1f, Math.Max(count, 0)).ToArray());
    }

    public virtual IDisposable Columns(params ReadOnlySpan<float> parts)
    {
        var count = parts.Length;
        if (count < 1 || ColumnCount > 0 || IsLine)
        {
            throw new PanelException(count < 1 ? $"Columns({count}): there must be at least one column." : "Columns cannot be inside other columns or a line.");
        }

        foreach (var part in parts)
        {
            if (!(part > 0) || !float.IsFinite(part))
            {
                throw new PanelException($"Columns: a part of the width cannot be {part.ToString(CultureInfo.InvariantCulture)}.");
            }
        }

        ColumnCount = count;
        return new Scope(() => ColumnCount = 0);
    }

    /// <summary>What is in a list has nothing to do with the columns that the list is in.</summary>
    protected IDisposable OutsideOfColumns()
    {
        var count = ColumnCount;
        ColumnCount = 0;
        return new Scope(() => ColumnCount = count);
    }

    protected void CheckOffer(PanelDrag item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Last is not (PanelControlKind.Row or PanelControlKind.Button))
        {
            throw new PanelException($"In the panel \"{panel}\", Offer does not follow a row or a button.");
        }
    }

    protected void CheckAccept(Func<PanelDrop, DropAnswer?> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        if (Last == null)
        {
            throw new PanelException($"In the panel \"{panel}\", Accept does not follow a row, a button, a canvas or a list.");
        }
    }

    /// <summary>Every control passes here once.</summary>
    protected void Claim(string id)
    {
        Last = null;
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new PanelException($"A control in the panel \"{panel}\" has no id.");
        }

        if (!_ids.Add(id))
        {
            throw new PanelException($"Two controls in the panel \"{panel}\" have the id \"{id}\". Give each one its own, for example \"{id}.2\".");
        }
    }

    protected void Claim<T>(string id, T? min, T? max) where T : struct, INumber<T>
    {
        Claim(id);
        if (min > max)
        {
            throw new PanelException($"The control \"{id}\" in the panel \"{panel}\" goes from {min} to {max}: the lowest is above the highest.");
        }
    }

    protected void ClaimScroll(string id)
    {
        Claim(id);
        if (ColumnCount > 0 || IsLine)
        {
            throw new PanelException($"The scrolling part \"{id}\" cannot be in columns or a line.");
        }
    }

    /// <summary>The numbers of a vector are three controls, for a person and for an agent.</summary>
    protected static string PartOf(string id, int axis)
    {
        return $"{id}.{"xyz"[axis]}";
    }

    protected string LabelOf(string id, string? label)
    {
        return label ?? language.Fetch($"{_texts}.{id}", Words(id));
    }

    protected static bool IsWhole<T>() where T : struct, INumber<T>
    {
        return T.One / (T.One + T.One) == T.Zero;
    }

    protected static string Write<T>(T value) where T : struct, INumber<T>
    {
        return value.ToString(null, CultureInfo.InvariantCulture);
    }

    /// <summary>Reads what a person or an agent wrote. Without limits, but never something that is not a number of this type.</summary>
    protected static bool TryRead<T>(string text, string? unit, out T value) where T : struct, INumber<T>
    {
        value = default;
        text = text.Trim();
        if (unit != null && text.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^unit.Length];
        }

        // A comma is what a German or Arabic keyboard has beside the zero.
        if (!double.TryParse(text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || !double.IsFinite(number) || (IsWhole<T>() && !double.IsInteger(number)))
        {
            return false;
        }

        try
        {
            value = T.CreateChecked(number);
            return T.IsFinite(value);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    protected static string WriteColor(uint color)
    {
        return $"#{color & 0xFFFFFF:X6}";
    }

    protected static bool TryReadColor(string text, out uint color)
    {
        var digits = text.Trim().TrimStart('#');
        color = 0;
        return digits.Length == 6 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color);
    }

    private static string Words(string id)
    {
        // "materials.wall_color" is "Wall color".
        var words = id[(id.LastIndexOf('.') + 1)..].Replace('_', ' ').Replace('-', ' ');
        return words.Length == 0 ? id : char.ToUpperInvariant(words[0]) + words[1..];
    }

    protected sealed class Scope(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose()
        {
            _end?.Invoke();
            _end = null;
        }
    }
}
