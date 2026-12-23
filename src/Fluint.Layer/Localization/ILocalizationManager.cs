//
// ILocalizationManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Localization;

/// <summary>The words on the screen, in the language the person chose.</summary>
/// <remarks>
///     <para>
///         The English text stands in the code, next to its name: <c>Fetch("map.tool.block", "Block")</c>. So the English is
///         always complete, and a translation only has to replace it.
///     </para>
///     <para>
///         For another language a text is looked up in three places: the person's file <c>langs/&lt;language&gt;.json</c>,
///         then the <see cref="ITranslationPack" /> of any module, then the English in the code.
///     </para>
///     <para>
///         Ask again on every frame instead of keeping the text: then a new language shows at once.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILocalizationManager : IModule
{
    /// <summary>For example <c>en_us</c> or <c>fr</c>: letters, digits, <c>_</c> and <c>-</c>.</summary>
    /// <remarks>A language nobody has translated yet is allowed. It shows English until it has records.</remarks>
    string ActiveLanguage
    {
        get;
        set;
    }

    /// <summary>The languages that have a file or a pack, and English.</summary>
    string[] FetchLanguages();

    /// <summary>The text of a record, or its name when there is none. For names that are not known in advance.</summary>
    string Fetch(string recordName);

    /// <summary>The text of a record, or the English when it is not translated.</summary>
    /// <param name="recordName">Unique and stable, with the part of the program in front: <c>map.tool.block</c>.</param>
    /// <param name="english">What it says in English.</param>
    string Fetch(string recordName, string english);

    /// <summary>Stores a text in the file of the active language.</summary>
    void CreateRecord(string recordName, string recordData);
}
