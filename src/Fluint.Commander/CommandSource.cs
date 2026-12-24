//
// CommandSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Commander;

/// <summary>The commands of the console. They run through the gateway, so they are in the audit log, whoever chose them.</summary>
public sealed class CommandSource : IFindSource, IDisposable
{
    // Above everything else: whoever types the whole name and a value after it means the command.
    private const double Typed = 120;

    // Of what a command answers. The rest can be read on the console.
    private const int LongestAnswer = 400;

    private static readonly PanelIcon Icon = new("command", [[new(0.2f, 0.25f), new(0.45f, 0.5f), new(0.2f, 0.75f)], [new(0.52f, 0.78f), new(0.85f, 0.78f)]]);

    private readonly ICommandGateway? _gateway;
    private readonly ILocalizationManager? _texts;
    private volatile Func<FindRequest, IReadOnlyList<Found>>? _look;

    public CommandSource(ICommandGateway? gateway = null, ILocalizationManager? texts = null)
    {
        (_gateway, _texts) = (gateway, texts);
        if (gateway != null)
        {
            gateway.CommandsChanged += Forget;
        }
    }

    public string Id => "commander.commands";

    public string Title => _texts.Text("commands", "Commands");

    public int Order => 25;

    public void Dispose()
    {
        if (_gateway != null)
        {
            _gateway.CommandsChanged -= Forget;
        }
    }

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        return _look ??= Look(Lines());
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(choice);
        // As it is now, and only if it is one that this caller may use.
        if (_gateway?.List(choice.By).FirstOrDefault(known => known.Descriptor.Name == found.Id)?.Descriptor is not { } command)
        {
            return Task.FromResult(new FoundOutcome(_texts.Text("command.not_allowed", "The command {0} is not available.", found.Id), true));
        }

        var arguments = JsonSerializer.SerializeToElement(choice.Values.Where(value => command.FindParameter(value.Key) != null)
            .ToDictionary(value => value.Key, value => ValueOf(command.FindParameter(value.Key), value.Value)));
        var (gateway, by) = (_gateway, choice.By);
        // One that may wait does not run here, or the window would wait with it.
        return command.Thread == CommandThread.Caller
            ? Task.Run(() => OutcomeOf(found, gateway.Invoke(by, found.Id, arguments)))
            : Task.FromResult(OutcomeOf(found, gateway.Invoke(by, found.Id, arguments)));
    }

    private void Forget()
    {
        _look = null;
    }

    private static object ValueOf(CommandParameter parameter, string value)
    {
        return parameter.IsArray ? value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : value;
    }

    private static FoundOutcome OutcomeOf(Found found, CommandResult result)
    {
        var text = result.Message is { Length: > 0 } message ? message : result.Data is { } data ? JsonSerializer.Serialize(data) : "";
        return new FoundOutcome(text.Length == 0 ? found.Id : $"{found.Id}: {text}".Short(LongestAnswer), result.Status != CommandStatus.Success);
    }

    // Plain data without anything of the modules the commands are from: a search goes on while one of them is replaced.
    private List<Line> Lines()
    {
        if (_gateway == null)
        {
            return [];
        }

        // An agent sees that there are others, and that they are not for it. The gateway would refuse them anyway.
        var forAgents = _gateway.List(CommandCaller.Agent("", null)).Select(command => command.Descriptor.Name).ToHashSet(StringComparer.Ordinal);
        var warning = _texts.Text("command.dangerous", "This reaches beyond the editor: it can change files, end the program or run code, and cannot always be undone.");
        return
        [
            .. _gateway.List(CommandCaller.Console).Select(command => command.Descriptor).Select(command => new Line(command.Name, command.Description.FirstSentence(90),
                [.. command.Parameters.Select(parameter => parameter.Detached())], !forAgents.Contains(command.Name), command.Access == CommandAccess.Dangerous ? warning : null))
        ];
    }

    private Func<FindRequest, IReadOnlyList<Found>> Look(List<Line> lines)
    {
        var tooMany = _texts.Text("command.too_many", "It takes no more values than these");
        return request =>
        {
            var found = request.Best(lines, line => line.Name, line => (line.Name, line.Description), (line, match) => line.Found(match));
            var words = Split(request.Words.Text);
            if (words.Count < 2 || lines.FirstOrDefault(line => line.Name.Equals(words[0], StringComparison.OrdinalIgnoreCase)) is not { } typed)
            {
                return found;
            }

            var given = Assign(typed.Values, [.. words.Skip(1)], out var isAll);
            return
            [
                typed.Found(new FindMatch(Typed, [.. Enumerable.Range(0, typed.Name.Length)])) with { Given = given, Problem = isAll ? null : tooMany },
                .. found.Where(other => other.Id != typed.Name)
            ];
        };
    }

    /// <summary>Which value each word is for: by its place, or by its name as on the console.</summary>
    internal static Dictionary<string, string> Assign(IReadOnlyList<CommandParameter> values, IReadOnlyList<string> words, out bool isAll)
    {
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        var next = 0;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i].StartsWith("--", StringComparison.Ordinal) && words[i].Length > 2)
            {
                var parts = words[i][2..].Split('=', 2);
                if (values.FirstOrDefault(value => CommandNaming.Normalize(value.Name) == CommandNaming.Normalize(parts[0])) is { } named)
                {
                    given[named.Name] = parts.Length > 1 ? parts[1] : named.Kind == CommandParameterKind.Boolean ? "true" : i + 1 < words.Count ? words[++i] : "";
                    continue;
                }
            }

            while (next < values.Count && given.ContainsKey(values[next].Name))
            {
                next++;
            }

            if (next == values.Count)
            {
                isAll = false;
                return given;
            }

            if (values[next].IsArray || values[next].Rest)
            {
                given[values[next].Name] = string.Join(' ', words.Skip(i));
                break;
            }

            given[values[next].Name] = words[i];
        }

        isAll = true;
        return given;
    }

    // At spaces, except inside of quotes.
    internal static List<string> Split(string text)
    {
        var (words, word, isQuoted, isWord) = (new List<string>(), new StringBuilder(), false, false);
        foreach (var letter in text)
        {
            if (letter == '"')
            {
                (isQuoted, isWord) = (!isQuoted, true);
            }
            else if (!isQuoted && char.IsWhiteSpace(letter))
            {
                End();
            }
            else
            {
                word.Append(letter);
                isWord = true;
            }
        }

        End();
        return words;

        void End()
        {
            if (isWord)
            {
                words.Add(word.ToString());
                word.Clear();
                isWord = false;
            }
        }
    }

    private sealed record Line(string Name, string Description, IReadOnlyList<CommandParameter> Values, bool IsPersonOnly, string? Warning)
    {
        public Found Found(FindMatch match)
        {
            return new Found(Name, Name, match.Score)
            {
                Marked = match.Marked, Note = Description, Icon = Icon, Values = Values, IsPersonOnly = IsPersonOnly, Warning = Warning
            };
        }
    }
}
