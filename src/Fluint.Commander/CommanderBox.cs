//
// CommanderBox.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Commander;

/// <summary>The box over everything that finds and runs, and that asks the AI agent.</summary>
/// <remarks>
///     An agent can read and use it like every panel, with texts of its own: what it types never shows up in the box of the person.
///     What it chooses runs as the agent, so its access decides. Asking an agent is for the person only.
/// </remarks>
public sealed class CommanderBox : IPanelOverlay
{
    // Enter pressed before the results are there waits for them so long.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(200);

    // Whoever types fast and presses Enter must have had time to see that nothing was found, and that the agent would be asked.
    private static readonly TimeSpan Notice = TimeSpan.FromMilliseconds(300);

    private const string AskId = "ask";

    private static readonly PanelIcon AskIcon = new("ask", [[new(0.15f, 0.2f), new(0.85f, 0.2f), new(0.85f, 0.7f), new(0.5f, 0.7f), new(0.3f, 0.9f), new(0.3f, 0.7f), new(0.15f, 0.7f), new(0.15f, 0.2f)]]);

    private readonly Conversation _agents;
    private readonly IFinder _finder;
    private readonly InstancedView<IReadOnlyList<CommanderLine>> _lines;
    private readonly InstancedView<IReadOnlyList<PanelSource>> _panels;
    private readonly IInputScript? _script;
    private readonly ILocalizationManager? _texts;
    private readonly LevelWorkspace _workspace;
    private Page _ofAgent = new();
    private Page _page = new();

    public CommanderBox(ModulePacket packet, IFinder finder, LevelWorkspace workspace, Layer.Chat.IChats? chats = null, Layer.Secrets.ISecrets? secrets = null,
        IInputScript? script = null, ILocalizationManager? texts = null)
    {
        (_finder, _workspace, _script, _texts) = (finder, workspace, script, texts);
        _agents = new Conversation(workspace, chats, secrets, texts);
        _lines = packet.ViewInstances<IReadOnlyList<CommanderLine>>(modules => [.. modules.OfType<CommanderLine>()]);
        _panels = packet.ViewInstances<IReadOnlyList<PanelSource>>(modules => [.. modules.OfType<PanelSource>()]);
    }

    private CommanderLine? Line => _lines.Value.FirstOrDefault();

    public string Id => IPanelOverlays.Commander;

    public string Title => _texts.Text("title", "Commander");

    public bool IsOpen
    {
        get;
        private set;
    }

    public OverlayPlace Place
    {
        get;
    } = new(OverlayEdge.Top, 84, 560, true);

    public void Open()
    {
        (IsOpen, _page) = (true, new Page());
    }

    /// <summary>Opens it to write the next message in a chat, instead of to search.</summary>
    internal void OpenFor(StableId chat)
    {
        Open();
        _page.Chat = chat;
    }

    public void Close()
    {
        (IsOpen, _page) = (false, new Page());
        _finder.Rest();
    }

    public void Draw(IPanelUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var by = Caller();
        // Through panel-input an agent uses a page of its own. With its script it uses the mouse and the keys of the box on the screen.
        var page = CommandContext.Current is { Caller.Kind: CommandCallerKind.Agent } ? _ofAgent : _page;
        if (page.Running is { IsCompleted: true } done)
        {
            (page.Running, page.Notice) = (null, done.Result);
        }

        if (page.Asking != null)
        {
            DrawValue(ui, page, page.Asking, by);
        }
        else if (!page.Chat.IsNone)
        {
            DrawReply(ui, page, by);
        }
        else
        {
            DrawSearch(ui, page, by);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Searching
    // ---------------------------------------------------------------------------------------------------------

    private void DrawSearch(IPanelUi ui, Page page, CommandCaller by)
    {
        var key = ui.Search("words", ref page.Text, _texts.Text("search", "Search, run a command, or ask the agent"), page.TakeFocus());
        if (key == SearchKey.Typed)
        {
            (page.Chosen, page.EnteredAt, page.Notice, page.NothingSince) = (null, null, null, null);
        }

        var words = page.Text.Trim();
        var results = page == _ofAgent ? _finder.FindNow(words) : _finder.Find(words);
        var groups = GroupsFor(words, results);
        var rows = groups.SelectMany(group => group.Items).ToList();
        if (words.Length > 0 && rows.Count == 0 && results.IsDone)
        {
            page.NothingSince ??= Stopwatch.GetTimestamp();
        }
        else
        {
            page.NothingSince = null;
        }

        // Where the keys are: on what the person moved to, as long as it is there, and otherwise on the first.
        List<string> ids = [.. rows.Select(IdOf), .. words.Length > 0 ? [AskId] : Array.Empty<string>()];
        var isMoved = page.Chosen != null && ids.Contains(page.Chosen);
        var chosen = isMoved ? page.Chosen : rows.Count > 0 ? ids[0] : page.NothingSince != null ? AskId : null;
        if (key is SearchKey.Up or SearchKey.Down && ids.Count > 0)
        {
            var at = chosen == null ? -1 : ids.IndexOf(chosen);
            chosen = page.Chosen = ids[((key == SearchKey.Down ? at + 1 : Math.Max(at, 0) - 1) + ids.Count) % ids.Count];
            (isMoved, page.Notice) = (true, null);
        }

        FoundIn? wanted = null;
        var asks = key == SearchKey.CommandEnter && words.Length > 0;
        if (key == SearchKey.Enter)
        {
            page.EnteredAt = Stopwatch.GetTimestamp();
        }

        if (page.EnteredAt is { } entered && (isMoved || results.IsDone || Stopwatch.GetElapsedTime(entered) > Patience))
        {
            page.EnteredAt = null;
            wanted = rows.FirstOrDefault(row => IdOf(row) == chosen);
            asks |= chosen == AskId && (isMoved || (page.NothingSince is { } since && Stopwatch.GetElapsedTime(since) > Notice));
        }

        // Whatever the keys are on. While it is not there yet, there is nothing to wait for that the person has seen.
        wanted = key == SearchKey.ShiftEnter ? rows.FirstOrDefault(row => IdOf(row) == chosen && row.Item.Ways.Count > 1) ?? rows.FirstOrDefault(row => row.Item.IsForAll) : wanted;
        var way = wanted?.Item.Ways.ElementAtOrDefault(key == SearchKey.ShiftEnter ? 1 : 0)?.Id;
        var adds = false;
        foreach (var group in groups)
        {
            ui.Heading(group.Title);
            foreach (var item in group.Items)
            {
                using (item.Item.IsPersonOnly ? ui.PersonOnly() : null)
                {
                    var action = ui.Row(IdOf(item), item.Item.Title, selected: IdOf(item) == chosen, hint: item.Item.Problem, look: LookOf(item.Item));
                    adds |= action == RowAction.Add && item.Item.CanAdd;
                    if (item.Item.Answer == null)
                    {
                        wanted = Pressed(action) || action == RowAction.Add ? item : wanted;
                    }
                    else if (IdOf(item) != chosen)
                    {
                        page.Chosen = Pressed(action) ? IdOf(item) : page.Chosen; // A click reads the answer. What to do about it stands below that.
                    }
                    else if (AnswerOf(ui, item.Item) is { } pressed)
                    {
                        (wanted, way) = (item, pressed.Id);
                    }
                }
            }
        }

        if (page.NothingSince != null)
        {
            ui.Text(_texts.Text("nothing", "Nothing in Fluint has this name."), ThemeColor.Muted);
        }

        foreach (var problem in results.Problems.Take(2))
        {
            ui.Text(problem.Short(160), ThemeColor.Muted);
        }

        if (words.Length > 0)
        {
            using (ui.PersonOnly())
            {
                asks |= Pressed(ui.Row(AskId, _texts.Text("ask", "Ask the agent: {0}", words.Short(70)), selected: chosen == AskId,
                    look: new RowLook(AskIcon, ThemeColor.Accent) { IsRoomy = true, End = chosen == AskId ? "Enter" : AskKeys }));
            }
        }

        DrawNotice(ui, page);
        if (wanted != null)
        {
            Choose(page, wanted, by, adds, way);
        }
        else if (asks)
        {
            Ask(page, words, StableId.None, by);
        }
    }

    // Below the question, which has just been written: what there is to know, and what can be done about it.
    private FoundWay? AnswerOf(IPanelUi ui, Found found)
    {
        FoundWay? pressed = null;
        ui.Text(found.Answer!, ThemeColor.Muted);
        using (ui.Line())
        {
            for (var i = 0; i < found.Ways.Count; i++)
            {
                var hint = i switch { 0 => "Enter", 1 => "Shift+Enter", _ => null };
                pressed = ui.Button($"way.{found.Ways[i].Id}", found.Ways[i].Title, i == 0, hint) ? found.Ways[i] : pressed;
            }
        }

        return pressed;
    }

    private static string AskKeys => $"{CommandKey.Name}+Enter";

    private IReadOnlyList<FoundGroup> GroupsFor(string words, FindResults results)
    {
        if (words.Length > 0 || _panels.Value is not [var panels, ..])
        {
            return results.Groups;
        }

        // Before anything is typed: what was used last, and below it where most work begins, always in the same place.
        var first = panels.Suggestions.Select(found => new FoundIn(panels.Id, found)).ToList();
        var known = first.Select(IdOf).ToHashSet(StringComparer.Ordinal);
        var used = results.Groups.Select(group => group with { Items = [.. group.Items.Where(item => !known.Contains(IdOf(item)))] });
        return [.. used.Append(new FoundGroup(panels.Title, first)).Where(group => group.Items.Count > 0)];
    }

    private static string IdOf(FoundIn found)
    {
        return $"{found.Source}/{found.Item.Id}";
    }

    private static RowLook LookOf(Found found)
    {
        return new RowLook(found.Icon, IsFaded: found.Problem != null)
        {
            Note = found.Problem ?? found.Note, Keys = found.Keys, Marked = found.Marked, IsRoomy = true
        };
    }

    private static bool Pressed(RowAction action)
    {
        return action is RowAction.Select or RowAction.Activate;
    }

    private static void DrawNotice(IPanelUi ui, Page page)
    {
        if (page.Notice is { Text.Length: > 0 } notice)
        {
            ui.Text(notice.Text, notice.IsProblem ? ThemeColor.Problem : ThemeColor.Muted);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Choosing
    // ---------------------------------------------------------------------------------------------------------

    private void Choose(Page page, FoundIn found, CommandCaller by, bool adds, string? way)
    {
        var item = found.Item;
        if (item.Problem != null)
        {
            page.Notice = new FoundOutcome(item.Problem, true);
            return;
        }

        if (adds)
        {
            // It stays open, for the next one.
            var doing = _finder.Choose(found, new FoundChoice(by, item.Given) { Words = page.Text.Trim(), Adds = true });
            (page.Notice, page.Focuses) = (doing.IsCompletedSuccessfully ? doing.Result : null, true);
            return;
        }

        var asked = item.Values.Where(value => item.Given.TryGetValue(value.Name, out var given) ? CommandBinder.ProblemOf(value, given) != null : value.Required).ToList();
        if (asked.Count == 0 && item.Warning == null)
        {
            Run(page, found, item.Given, by, way);
            return;
        }

        page.Asking = new Asking(found, asked, new Dictionary<string, string>(item.Given, StringComparer.Ordinal));
        page.Asking.Begin(0);
        page.Notice = null;
        page.Focuses = true;
    }

    private void Run(Page page, FoundIn found, IReadOnlyDictionary<string, string> values, CommandCaller by, string? way = null)
    {
        var (isPerson, words) = (page == _page, page.Text.Trim());
        if (isPerson)
        {
            // Before it runs: what is chosen may open something that wants the keyboard.
            Close();
        }

        page.Asking = null;
        var doing = _finder.Choose(found, new FoundChoice(by, values) { Words = words, Way = way });
        if (isPerson && Line is { } line)
        {
            line.Follow(found.Item.Title, doing);
            return;
        }

        (page.Running, page.Notice) = doing.IsCompleted
            ? (null, doing.Result.Text.Length > 0 ? doing.Result : new FoundOutcome(_texts.Text("done", "{0}: done.", found.Item.Title)))
            : (doing, new FoundOutcome(_texts.Text("running", "Running {0}…", found.Item.Title)));
    }

    private void Ask(Page page, string text, StableId chat, CommandCaller by)
    {
        if (by.Kind == CommandCallerKind.Agent)
        {
            page.Notice = new FoundOutcome(_texts.Text("ask.person", "Only the person at the screen can ask an agent. Ask them."), true);
            return;
        }

        try
        {
            if (_agents.WhyNot(chat) is { } reason)
            {
                Close();
                _agents.LeaveInChat(text, chat, Line?.Layout);
                Line?.Tell(new FoundOutcome(reason, true));
                return;
            }

            var (used, answer) = _agents.Send(text, chat);
            Close();
            Line?.Follow(used, answer);
        }
        catch (Exception exception) when (exception is LevelEditException or PanelException)
        {
            // It stays open, with the text in it.
            page.Notice = new FoundOutcome(exception is LevelEditException { Hint: { } hint } ? $"{exception.Message} {hint}" : exception.Message, true);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The values of a command, one after another
    // ---------------------------------------------------------------------------------------------------------

    private void DrawValue(IPanelUi ui, Page page, Asking asking, CommandCaller by)
    {
        var item = asking.Found.Item;
        var isLast = asking.At >= asking.Asked.Count;
        var given = string.Join("  ", item.Values.Where(value => asking.Given.ContainsKey(value.Name)).Select(value => $"{value.Name} {asking.Given[value.Name]}")).Short(60);
        ui.Heading(given.Length == 0 ? item.Title : $"{item.Title}  {given}");
        if (isLast)
        {
            Confirm(ui, page, asking, by);
            return;
        }

        var value = asking.Asked[asking.At];
        var key = ui.Search($"value.{value.Name}", ref asking.Text, value.Name, page.TakeFocus());
        if (key == SearchKey.Typed)
        {
            (asking.Chosen, asking.Problem) = (0, null);
        }
        else if (key == SearchKey.Back)
        {
            GoBack(page, asking);
            return;
        }

        ui.Text(About(value), ThemeColor.Muted);
        IReadOnlyList<string> all = value.Kind == CommandParameterKind.Boolean ? ["true", "false"] : value.EnumValues;
        var typed = asking.Text.Trim();
        var choices = all.Where(choice => choice.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(12).ToList();
        if (key is SearchKey.Up or SearchKey.Down && choices.Count > 0)
        {
            asking.Chosen = (asking.Chosen + (key == SearchKey.Down ? 1 : choices.Count - 1)) % choices.Count;
        }

        asking.Chosen = Math.Clamp(asking.Chosen, 0, Math.Max(choices.Count - 1, 0));
        var next = key is SearchKey.Enter or SearchKey.CommandEnter ? choices.Count > 0 ? choices[asking.Chosen] : typed : null;
        for (var i = 0; i < choices.Count; i++)
        {
            next = Pressed(ui.Row($"choice/{choices[i]}", choices[i], selected: i == asking.Chosen, look: new RowLook { IsRoomy = true })) ? choices[i] : next;
        }

        if (asking.Problem != null)
        {
            ui.Text(asking.Problem, ThemeColor.Problem);
        }

        if (choices.Count == 0)
        {
            var isRun = asking.At == asking.Asked.Count - 1 && item.Warning == null;
            next = Pressed(ui.Row("next", isRun ? _texts.Text("run", "Run {0}", item.Title) : _texts.Text("next", "Next"), selected: true, look: new RowLook { IsRoomy = true, End = "Enter" }))
                ? typed
                : next;
        }

        if (next == null)
        {
            return;
        }

        if (CommandBinder.ProblemOf(value, next) is { } problem)
        {
            asking.Problem = $"{value.Name}: {problem}";
            page.Focuses = true;
            return;
        }

        asking.Given[value.Name] = next;
        asking.Begin(asking.At + 1);
        page.Focuses = true;
        if (asking.At == asking.Asked.Count && item.Warning == null)
        {
            Run(page, asking.Found, asking.Given, by);
        }
    }

    // A command that reaches beyond the editor runs only after a second Enter.
    private void Confirm(IPanelUi ui, Page page, Asking asking, CommandCaller by)
    {
        ui.Text(asking.Found.Item.Warning!, ThemeColor.Problem);
        var text = "";
        var key = ui.Search("confirm", ref text, _texts.Text("confirm", "Enter runs it, Esc does not"), page.TakeFocus());
        if (key == SearchKey.Back)
        {
            GoBack(page, asking);
        }
        else if (Pressed(ui.Row("run", _texts.Text("run", "Run {0}", asking.Found.Item.Title), selected: true, look: new RowLook { IsRoomy = true, End = "Enter" })) || key == SearchKey.Enter)
        {
            Run(page, asking.Found, asking.Given, by);
        }
    }

    private static void GoBack(Page page, Asking asking)
    {
        page.Focuses = true;
        if (asking.At == 0)
        {
            page.Asking = null;
            return;
        }

        asking.Begin(asking.At - 1);
    }

    private string About(CommandParameter value)
    {
        var parts = new List<string>();
        if (value.Description.Length > 0)
        {
            parts.Add(value.Description);
        }

        var kind = value.Kind switch
        {
            CommandParameterKind.Integer => _texts.Text("kind.integer", "A whole number"),
            CommandParameterKind.Number => _texts.Text("kind.number", "A number"),
            CommandParameterKind.Boolean => _texts.Text("kind.boolean", "true or false"),
            CommandParameterKind.Enum => _texts.Text("kind.choice", "One of these"),
            CommandParameterKind.FilePath => _texts.Text("kind.file", "The path of a file"),
            CommandParameterKind.Json => "JSON",
            _ => _texts.Text("kind.text", "Text")
        };
        kind += (value.Minimum, value.Maximum) switch
        {
            ({ } least, { } most) => _texts.Text("limits", " from {0} to {1}", least, most),
            ({ } least, null) => _texts.Text("limits.least", ", {0} or more", least),
            (null, { } most) => _texts.Text("limits.most", ", {0} or less", most),
            _ => ""
        };
        parts.Add($"{(value.IsArray ? _texts.Text("kind.several", "{0}; several with spaces between them", kind) : kind)}.");
        if (value.Default is { } normal && normal.ToString() is { Length: > 0 } text)
        {
            parts.Add(_texts.Text("default", "Normally {0}.", text));
        }

        return string.Join(' ', parts);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The next message of a chat
    // ---------------------------------------------------------------------------------------------------------

    private void DrawReply(IPanelUi ui, Page page, CommandCaller by)
    {
        ui.Heading(_agents.TitleOf(page.Chat));
        using (ui.PersonOnly())
        {
            var key = ui.Search("reply", ref page.Text, _texts.Text("reply.write", "Write to the agent"), page.TakeFocus());
            page.Notice = key == SearchKey.Typed ? null : page.Notice;
            var words = page.Text.Trim();
            if (key == SearchKey.Back)
            {
                (page.Chat, page.Focuses) = (StableId.None, true);
                return;
            }

            var sends = words.Length > 0 && Pressed(ui.Row(AskId, _texts.Text("reply.send", "Reply: {0}", words.Short(70)), selected: true,
                look: new RowLook(AskIcon, ThemeColor.Accent) { IsRoomy = true, End = "Enter" }));
            DrawNotice(ui, page);
            if (words.Length > 0 && (sends || key is SearchKey.Enter or SearchKey.CommandEnter))
            {
                Ask(page, words, page.Chat, by);
            }
        }
    }

    private CommandCaller Caller()
    {
        return CommandContext.Current?.Caller ?? (_script is { IsAgentPlaying: true } ? CommandCaller.Agent("script", null) : CommandCaller.Person(_workspace.Map.User));
    }

    // What is in the box. The one of the person begins anew each time it opens.
    private sealed class Page
    {
        public string Text = "";

        /// <summary>The row the person moved to, or null for the first.</summary>
        public string? Chosen;

        public Asking? Asking;
        public StableId Chat;
        public long? EnteredAt;
        public bool Focuses = true;
        public long? NothingSince;
        public FoundOutcome? Notice;
        public Task<FoundOutcome>? Running;

        public bool TakeFocus()
        {
            var focuses = Focuses;
            Focuses = false;
            return focuses;
        }
    }

    private sealed class Asking(FoundIn found, IReadOnlyList<CommandParameter> asked, Dictionary<string, string> given)
    {
        public FoundIn Found => found;

        public IReadOnlyList<CommandParameter> Asked => asked;

        public Dictionary<string, string> Given => given;

        public int At;
        public int Chosen;
        public string? Problem;
        public string Text = "";

        /// <summary>Asks for one of them, beginning with what was given for it before.</summary>
        public void Begin(int at)
        {
            (At, Chosen, Problem, Text) = (at, 0, null, "");
            if (at < asked.Count && given.Remove(asked[at].Name, out var before))
            {
                Text = before;
                Problem = CommandBinder.ProblemOf(asked[at], before) is { } problem ? $"{asked[at].Name}: {problem}" : null;
            }
        }
    }
}
