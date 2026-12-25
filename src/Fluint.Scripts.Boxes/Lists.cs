//
// Lists.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes for lists, texts and the time.</summary>
public sealed class Lists : IScriptBoxes
{
    // A list that grows in every round is copied in every round.
    private const int Longest = 1_000_000;

    [ScriptBox("count-items", "How many things are in a list.", Output = "count")]
    public static int Count<T>(ScriptList<T> list)
    {
        return list.Count;
    }

    [ScriptBox("item", "One thing of a list. Outside of the list it is the other one.", Output = "item")]
    public static T Item<T>(ScriptList<T> list, [Value("Which one. The first is 1.")] int number, T otherwise = default!)
    {
        return number >= 1 && number <= list.Count ? list[number - 1] : otherwise;
    }

    [ScriptBox("has-item", "Whether something is in a list.")]
    public static bool Has<T>(ScriptList<T> list, T item)
    {
        return list.Items.IndexOf(item, null) >= 0;
    }

    [ScriptBox("add-item", "A list with one thing more at its end.", Output = "list")]
    public static ScriptList<T> Add<T>(ScriptList<T> list, T item)
    {
        return list.Count >= Longest ? throw new Layer.Playing.ScriptException("", $"The list would have more than {Longest} things.") : new ScriptList<T>([.. list.Items, item]);
    }

    [ScriptBox("join-texts", "Puts two texts behind each other.", Output = "text")]
    public static string Join(string a = "", string b = "")
    {
        return a.Length + b.Length > Longest ? throw new Layer.Playing.ScriptException("", $"The text would have more than {Longest} letters.") : a + b;
    }

    [ScriptBox("begins-with", "Whether a text begins with another one.")]
    public static bool BeginsWith([Value("The text to look at.")] string text = "", [Value("What it begins with. Every text begins with an empty one.")] string with = "")
    {
        return text.StartsWith(with, StringComparison.Ordinal);
    }

    [ScriptBox("text-of-number", "Writes a number.", Output = "text")]
    public static string TextOf(double number, [Value("How many digits after the point, at most.", Min = 0, Max = 15)] int digits = 2)
    {
        return (Math.Round(number, digits) + 0.0).ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
    }

    [ScriptBox("time", "How long the script has been running, in seconds.", Output = "seconds")]
    public static double Time(IScript script)
    {
        return script.Time;
    }
}
