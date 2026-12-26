//
// Page.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.InteropServices.JavaScript;

namespace Fluint.Browser;

/// <summary>What the page and Fluint tell each other. The other half is <c>main.js</c>.</summary>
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

    /// <summary>What the person wants since the last time, in order: a word, or a word, a colon and a name. See <see cref="Host" />.</summary>
    [JSImport("takeWishes", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    public static partial string[] TakeWishes();

    /// <summary>The bytes of the file that the last wish was about.</summary>
    [JSImport("takeFile", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static partial byte[] TakeFile();

    /// <summary>Something for the person to read, which goes away by itself.</summary>
    [JSImport("say", Module)]
    public static partial void Say(string text, bool isProblem);

    /// <summary>A project was opened, with this level.</summary>
    [JSImport("opened", Module)]
    public static partial void Opened(string level);

    /// <summary>What the browser has kept under this name, or empty.</summary>
    [JSImport("recall", Module)]
    public static partial string Recall(string name);

    /// <summary>Keeps something for the next time. It stays in this browser.</summary>
    [JSImport("keep", Module)]
    public static partial void Keep(string name, string text);

    /// <summary>A file could not be opened.</summary>
    [JSImport("refused", Module)]
    public static partial void Refused(string name);

    /// <summary>The samples that belong to the page: the name of one, its title, the name of the next one.</summary>
    [JSImport("samples", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    public static partial string[] Samples();

    [JSImport("askForSample", Module)]
    public static partial void AskForSample(string name);

    /// <summary>Lets the person choose a file.</summary>
    [JSImport("askForFile", Module)]
    public static partial void AskForFile();

    /// <summary>Gives the person a file, as a download.</summary>
    [JSImport("give", Module)]
    public static partial void Give(string name, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] content);

    /// <summary>Keeps the whole project for the next time, in place of what was kept before. It stays in this browser.</summary>
    [JSImport("keepProject", Module)]
    public static partial void KeepProject([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] content);

    /// <summary>Whether the person sits at a Mac.</summary>
    [JSImport("isMac", Module)]
    public static partial bool IsMac();

    /// <summary>Whether somebody types text now, so that the browser helps with letters that take several keys.</summary>
    [JSImport("types", Module)]
    public static partial void Types(bool isTyping);

    /// <summary>Whether somebody walks through the level. With fingers they need keys on the screen for it.</summary>
    [JSImport("walks", Module)]
    public static partial void Walks(bool isWalking);

    /// <summary>A result for the program that has asked for it.</summary>
    [JSImport("result", Module)]
    public static partial void Result(string text);
}
