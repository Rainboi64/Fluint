//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Panel;

internal static class Texts
{
    /// <summary>A text of this panel. The English is in the code, and is what is shown when nobody has translated it.</summary>
    public static string Text(this ILocalizationManager? texts, string name, string english, params object[] parts)
    {
        return ScriptWords.Fetch(texts, $"panel.{name}", english, parts);
    }
}
