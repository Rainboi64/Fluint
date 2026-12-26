//
// WheelOffers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;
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
    private static readonly (string Offer, WheelPlace Place, string Word, Key Letter)[] Places =
    [
        ("open", WheelPlace.Up, "Go inside", Key.I), ("disconnect", WheelPlace.Right, "Unplug", Key.U), ("duplicate", WheelPlace.DownRight, "Duplicate", Key.D), ("comment", WheelPlace.Down, "Comment", Key.C),
        ("gather", WheelPlace.Left, "Function", Key.F), ("delete", WheelPlace.UpLeft, "Delete", Key.X), ("cut_wire", WheelPlace.UpLeft, "Delete", Key.X)
    ];

    public WheelOffer? Offer()
    {
        if (board.Drawing is not { } drawing || board.View.Drawing is not { } seen)
        {
            return null;
        }

        return seen.Selected.Count == 0 && seen.Wire == null ? new WheelOffer(texts.Text("wheel.of.nothing", "Nothing selected"), [.. OfNothing(drawing, seen.Pointer)])
            : new WheelOffer(seen.Selected.Count > 1 ? texts.Text("wheel.of.boxes", "{0} selected", seen.Selected.Count) : seen.Wire != null ? texts.Text("wheel.of.wire", "Wire selected") : texts.Text("wheel.of.box", "Box selected"),
                [.. OfThings(seen.Pointer ?? seen.Center)]);
    }

    private IEnumerable<WheelSlice> OfThings(Vector2 at)
    {
        var all = offers.Of(at);
        return from known in Places
               let offer = all.FirstOrDefault(offer => offer.Id == known.Offer)
               where offer != null
               select new WheelSlice(offer.Id, texts.Text($"wheel.{known.Offer}", known.Word), known.Letter, offer.Run) 
               {
                   Place = known.Place, Problem = offer.Problem, Action = offer.Binding, Shortcut = offer.Keys is [var usual, ..] ? usual.Name : null,
                   OtherWords = known.Offer == "duplicate" ? texts.Text("wheel.duplicate.words", "copy clone") : null
               };
    }

    private IEnumerable<WheelSlice> OfNothing(ScriptDrawing drawing, Vector2? at)
    {
        var none = drawing.Script.Variables.IsEmpty ? texts.Text("wheel.no_variables", "The script has no variables yet.") : null;
        yield return Box("if", WheelPlace.Up, texts.Text("wheel.if", "If"), Key.I);
        yield return Box("for-each", WheelPlace.UpRight, texts.Text("wheel.for_each", "For each"), Key.F);
        yield return List("set", WheelPlace.Right, texts.Text("wheel.set", "Set"), Key.S, choice => choice.Kind.StartsWith(ScriptKinds.Set, StringComparison.Ordinal), none);
        yield return List("get", WheelPlace.DownRight, texts.Text("wheel.get", "Get"), Key.G, choice => choice.Kind.StartsWith(ScriptKinds.Get, StringComparison.Ordinal), none);
        var maths = ScriptWords.Fetch(texts, "group.maths", "Work something out");
        yield return List("maths", WheelPlace.Down, texts.Text("wheel.maths", "Maths"), Key.M, choice => choice.Group == maths);
        yield return List("call", WheelPlace.DownLeft, texts.Text("wheel.call", "Call"), Key.C, choice => choice.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) || ScriptFiles.IsFunctionElsewhere(choice.Kind, out _, out _));
        var events = ScriptWords.Fetch(texts, "group.events", "When it happens");
        yield return List("event", WheelPlace.Left, texts.Text("wheel.event", "Event"), Key.E, choice => choice.Group == events,
            board.Function.Length > 0 ? texts.Text("wheel.no_events", "Nothing begins in a function. It is called.") : null);
        yield return List("search", WheelPlace.UpLeft, texts.Text("wheel.search", "Search"), Key.K, null);

        WheelSlice Box(string kind, WheelPlace place, string title, Key letter)
        {
            return new WheelSlice(kind, title, letter, () => hand.Put(kind, at)) { Place = place, Problem = drawing.Damage };
        }

        WheelSlice List(string id, WheelPlace place, string title, Key letter, Func<ScriptChoice, bool>? only, string? problem = null)
        {
            return new WheelSlice(id, title, letter, () => hand.Search(at, only)) { Place = place, Problem = drawing.Damage ?? problem };
        }
    }
}
