//
// ITranslationPack.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Localization;

/// <summary>
///     Translations a module brings along, for its own texts or for somebody else's. Every class that implements this is
///     found by the module scan.
/// </summary>
/// <remarks>The person's own file in <c>langs</c> wins over every pack.</remarks>
[Initialization(InitializationMethod.Instanced)]
public interface ITranslationPack : IModule
{
    /// <summary>The language, written like <see cref="ILocalizationManager.ActiveLanguage" />.</summary>
    string Language
    {
        get;
    }

    /// <summary>Record name to text. Read once, not on every frame.</summary>
    IReadOnlyDictionary<string, string> Records
    {
        get;
    }
}
