//
// WheelOffers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>What the script panel has on the wheel: something new when nothing is selected, and otherwise what can be done with it.</summary>
/// <remarks>It only says where things are. What they do is in <see cref="Offers" /> and <see cref="Hand" />, where the menu and the keys have it from.</remarks>
internal sealed class WheelOffers(Board board, Hand hand, Offers offers, ILocalizationManager? texts)
{
    // What is on the wheel of the map too has the same place there.
    private static readonly (string Offer, WheelPlace Place, string Word)[] Places =
    [
        ("open", WheelPlace.Up, "Go inside"), ("disconnect", WheelPlace.Right, "Unplug"), ("duplicate", WheelPlace.DownRight, "Copy"), ("comment", WheelPlace.Down, "Comment"),
        ("gather", WheelPlace.Left, "Function"), ("delete", WheelPlace.UpLeft, "Delete"), ("cut_wire", WheelPlace.UpLeft, "Delete")
    ];

    public IReadOnlyList<WheelSlice> Slices()
    {
        if (board.Drawing is not { } drawing || board.View.Drawing is not { } seen)
        {
            return [];
        }

        return seen.Selected.Count > 0 || seen.Wire != null ? [.. OfThings(seen.Pointer ?? seen.Center)] : [.. OfNothing(drawing, seen.Pointer)];
    }

    private IEnumerable<WheelSlice> OfThings(Vector2 at)
    {
        var all = offers.Of(at);
        return from known in Places
               let offer = all.FirstOrDefault(offer => offer.Id == known.Offer)
               where offer != null
               select new WheelSlice(offer.Id, known.Place, texts.Text($"wheel.{known.Offer}", known.Word), offer.Run) { Problem = offer.Problem };
    }

    private IEnumerable<WheelSlice> OfNothing(ScriptDrawing drawing, Vector2? at)
    {
        var none = drawing.Script.Variables.IsEmpty ? texts.Text("wheel.no_variables", "The script has no variables yet.") : null;
        yield return Box("if", WheelPlace.Up, texts.Text("wheel.if", "If"));
        yield return Box("for-each", WheelPlace.UpRight, texts.Text("wheel.for_each", "For each"));
        yield return List("set", WheelPlace.Right, texts.Text("wheel.set", "Set"), choice => choice.Kind.StartsWith(ScriptKinds.Set, StringComparison.Ordinal), none);
        yield return List("get", WheelPlace.DownRight, texts.Text("wheel.get", "Get"), choice => choice.Kind.StartsWith(ScriptKinds.Get, StringComparison.Ordinal), none);
        var maths = ScriptWords.Fetch(texts, "group.maths", "Work something out");
        yield return List("maths", WheelPlace.Down, texts.Text("wheel.maths", "Maths"), choice => choice.Group == maths);
        yield return List("call", WheelPlace.DownLeft, texts.Text("wheel.call", "Call"), choice => choice.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) || ScriptFiles.IsFunctionElsewhere(choice.Kind, out _, out _));
        var events = ScriptWords.Fetch(texts, "group.events", "When it happens");
        yield return List("event", WheelPlace.Left, texts.Text("wheel.event", "Event"), choice => choice.Group == events,
            board.Function.Length > 0 ? texts.Text("wheel.no_events", "Nothing begins in a function. It is called.") : null);
        yield return List("search", WheelPlace.UpLeft, texts.Text("wheel.search", "Search"), null);

        WheelSlice Box(string kind, WheelPlace place, string title)
        {
            return new WheelSlice(kind, place, title, () => hand.Put(kind, at)) { Problem = drawing.Damage };
        }

        WheelSlice List(string id, WheelPlace place, string title, Func<ScriptChoice, bool>? only, string? problem = null)
        {
            return new WheelSlice(id, place, title, () => hand.Search(at, only)) { Problem = drawing.Damage ?? problem };
        }
    }
}
