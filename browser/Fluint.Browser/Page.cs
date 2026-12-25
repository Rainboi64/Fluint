//
// Page.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.InteropServices.JavaScript;

namespace Fluint.Browser;

internal static partial class Page
{
    /// <summary>The address of the page.</summary>
    [JSImport("address", "fluint.page")]
    public static partial string Address();

    /// <summary>The look in the address, as in <c>?look=sketch</c>, or empty.</summary>
    [JSImport("look", "fluint.page")]
    public static partial string Look();

    /// <summary>Tells the page that there is something to see.</summary>
    [JSImport("firstPicture", "fluint.page")]
    public static partial void FirstPicture();
}
