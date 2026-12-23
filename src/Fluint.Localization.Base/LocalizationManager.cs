//
// LocalizationManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Modularity;
using Newtonsoft.Json;

namespace Fluint.Localization.Base;

/// <summary>Reads the translations from <c>langs/</c> next to the executable, and from the packs of modules.</summary>
public class LocalizationManager : ILocalizationManager, IHandoverState
{
    private const string LanguagesFolder = "langs";
    private const string English = "en_us";

    private readonly string _folder;
    private readonly Lock _gate = new();

    // Only strings, copied out of the packs, so that nothing here keeps a replaced module in memory.
    private readonly InstancedView<Dictionary<string, Dictionary<string, string>>> _packs;

    // Replaced as a whole and never changed, so the screen can read it while a command writes.
    private volatile Selected _selected = new(English, []);

    public LocalizationManager(ModulePacket packet) : this(packet, Path.Combine(AppContext.BaseDirectory, LanguagesFolder))
    {
    }

    /// <summary>For tests: any folder.</summary>
    internal LocalizationManager(ModulePacket packet, string folder)
    {
        _folder = folder;
        _packs = packet.ViewInstances(modules => Collect(modules.OfType<ITranslationPack>()));
        ActiveLanguage = English;
    }

    public string ActiveLanguage
    {
        get => _selected.Language;
        set
        {
            CheckName(value);
            lock (_gate)
            {
                _selected = new Selected(value, Read(value));
            }
        }
    }

    int IHandoverState.StateVersion => 1;

    // The records themselves are in the language's file, which the new version reads again.
    string IHandoverState.CaptureState()
    {
        return ActiveLanguage;
    }

    void IHandoverState.RestoreState(int version, string state)
    {
        ActiveLanguage = state;
    }

    public string Fetch(string recordName)
    {
        return Fetch(recordName, recordName);
    }

    public string Fetch(string recordName, string english)
    {
        var selected = _selected;
        return selected.Records.TryGetValue(recordName, out var text)
               || (_packs.Value.TryGetValue(selected.Language, out var pack) && pack.TryGetValue(recordName, out text))
            ? text
            : english;
    }

    public void CreateRecord(string recordName, string recordData)
    {
        lock (_gate)
        {
            var selected = _selected;
            var records = new Dictionary<string, string>(selected.Records) { [recordName] = recordData };
            Write(selected.Language, records);
            _selected = selected with { Records = records };
        }
    }

    public string[] FetchLanguages()
    {
        var files = Directory.Exists(_folder)
            ? Directory.GetFiles(_folder, "*.json").Select(file => Path.GetFileNameWithoutExtension(file)).Where(IsName)
            : [];
        return [.. files.Concat(_packs.Value.Keys).Append(English).Distinct().Order(StringComparer.Ordinal)];
    }

    private static Dictionary<string, Dictionary<string, string>> Collect(IEnumerable<ITranslationPack> packs)
    {
        var languages = new Dictionary<string, Dictionary<string, string>>();
        // In a fixed order, so that two packs with the same record always give the same result.
        foreach (var pack in packs.OrderBy(pack => pack.GetType().FullName, StringComparer.Ordinal))
        {
            if (!languages.TryGetValue(pack.Language, out var records))
            {
                languages.Add(pack.Language, records = []);
            }

            foreach (var (name, text) in pack.Records)
            {
                records.TryAdd(name, text);
            }
        }

        return languages;
    }

    // The name becomes a file name, and commands can come from an agent: no slashes and no dots.
    private static bool IsName(string? name)
    {
        return name is { Length: > 0 and <= 32 } && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-');
    }

    private static void CheckName(string? name)
    {
        if (!IsName(name))
        {
            throw new ArgumentException($"\"{name}\" is not a language. Use letters, digits, _ and -, for example en_us or fr.");
        }
    }

    private string PathOf(string language)
    {
        return Path.Combine(_folder, $"{language}.json");
    }

    private Dictionary<string, string> Read(string language)
    {
        var path = PathOf(language);
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var records = JsonConvert.DeserializeObject<Dictionary<string, string?>>(File.ReadAllText(path)) ?? [];
            return records.Where(record => record.Value != null).ToDictionary(record => record.Key, record => record.Value!);
        }
        catch (JsonException exception)
        {
            // Somebody's translation with one typo in it. Moved aside, so that the next record does not overwrite it.
            var aside = Path.Combine(_folder, $"{language}.json.broken-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}");
            File.Move(path, aside);
            ConsoleHelper.WriteWarning($"The language file '{path}' could not be read ({exception.Message}). It was kept as '{aside}'.");
            return [];
        }
    }

    // First beside it, then renamed over it: a crash in between leaves the old file whole.
    private void Write(string language, Dictionary<string, string> records)
    {
        Directory.CreateDirectory(_folder);
        var path = PathOf(language);
        var temporary = $"{path}.tmp";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(new SortedDictionary<string, string>(records, StringComparer.Ordinal), Formatting.Indented));
        File.Move(temporary, path, true);
    }

    private sealed record Selected(string Language, Dictionary<string, string> Records);
}
