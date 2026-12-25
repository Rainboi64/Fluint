//
// Page.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.InteropServices.JavaScript;

namespace Fluint.Browser;

/// <summary>What the page and the player tell each other. The other half is <c>main.js</c>.</summary>
internal static partial class Page
{
    private const string Module = "fluint.page";

    /// <summary>The address of the page.</summary>
    [JSImport("address", Module)]
    public static partial string Address();

    /// <summary>What stands behind the question mark in the address under this name, or empty.</summary>
    [JSImport("option", Module)]
    public static partial string Option(string name);

    /// <summary>Tells the page that there is something to see.</summary>
    [JSImport("firstPicture", Module)]
    public static partial void FirstPicture();

    /// <summary>What the person wants since the last time, in order: a word, or a word, a colon and a name. See <see cref="Player" />.</summary>
    [JSImport("takeWishes", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    public static partial string[] TakeWishes();

    /// <summary>The bytes of the file that the last wish was about.</summary>
    [JSImport("takeFile", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static partial byte[] TakeFile();

    /// <summary>What a part of the page says, by its id.</summary>
    [JSImport("label", Module)]
    public static partial void Label(string id, string text, string hint);

    /// <summary>Something for the person to read, which goes away by itself.</summary>
    [JSImport("say", Module)]
    public static partial void Say(string text, bool isProblem);

    /// <summary>How it is: <c>stopped</c>, <c>playing</c> or <c>paused</c>; the time of the level; <c>flying</c>, <c>foot</c> or empty;
    /// what the hand does: <c>holds</c>, <c>can</c> when there is something to take, or empty; and the line at the bottom.</summary>
    [JSImport("show", Module)]
    public static partial void Show(string state, string time, string walk, string hand, string hint);

    /// <summary>The project that is open has these levels.</summary>
    [JSImport("levels", Module)]
    public static partial void Levels([JSMarshalAs<JSType.Array<JSType.String>>] string[] names, string current);

    /// <summary>A result for the program that has asked for it.</summary>
    [JSImport("result", Module)]
    public static partial void Result(string text);
}
