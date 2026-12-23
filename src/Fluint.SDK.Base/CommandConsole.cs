using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Commands;
using Newtonsoft.Json;

namespace Fluint.SDK.Base;

public class CommandConsole : ICommandConsole
{
    private readonly IConfigurationManager _configurationManager;
    private readonly ICommandRunner _commandRunner;
    private readonly ICommandGateway _gateway;
    private readonly ICommandRegistry _registry;
    private readonly PromptConfiguration _promptConfiguration;
    private readonly SDKHistory _sdkHistory;

    private string _prompt;

    public CommandConsole(ModulePacket packet)
    {
        var commands = packet.GetInstances().OfType<ICommand>().ToList();
        _commandRunner = packet.CreateScoped<ICommandRunner>();

        // With a gateway, what is typed here goes through the same door as an agent's calls, as the caller
        // "console": allowed everything, and written to the same audit log. A host without one (a test, a
        // manifest from before the gateway existed) runs commands directly.
        if (packet.IsRegistered(typeof(ICommandGateway)))
        {
            _gateway = packet.GetSingleton<ICommandGateway>();
        }

        _registry = packet.GetSingleton<ICommandRegistry>();

        _configurationManager = packet.GetSingleton<IConfigurationManager>();
        _sdkHistory = _configurationManager.Get<SDKHistory>();

        _promptConfiguration = _configurationManager.Get<PromptConfiguration>();
        _prompt = _promptConfiguration.DefaultPrompt;
    }

    public void Execute(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        var (onlyCommand, arguments) = Parse(command);

        // Shown here too: a command returns its answer instead of printing it, so a script run with 'load'
        // would otherwise produce no output at all.
        Show(Execute(onlyCommand, arguments));
    }

    public void Listen()
    {
        while (true)
        {
            // Reading is outside the try on purpose: if the console itself is gone (no terminal attached),
            // retrying would spin forever, so that error ends the loop and reaches whoever started it.
            var command = ReadLine();

            try
            {
                Call(command);
            }
            catch (Exception e)
            {
                // One bad command must not end the console.
                ConsoleHelper.WriteError($"The command failed: {e.Message}");
            }
        }
    }

    // From https://stackoverflow.com/questions/298830/split-string-containing-command-line-parameters-into-string-in-c-sharp
    public (string command, string[] arguments) Parse(string input)
    {
        var inQuotes = false;

        var segments = Split(input, c =>
            {
                if (c == '\"')
                {
                    inQuotes = !inQuotes;
                }

                return !inQuotes && c == ' ';
            })
            .Select(arg => TrimMatchingQuotes(arg.Trim(), '\"'))
            .Where(arg => !string.IsNullOrEmpty(arg));

        var segmentArray = segments as string[] ?? segments.ToArray();
        var command = segmentArray.FirstOrDefault();
        var arguments = segmentArray.Skip(1);

        return (command, arguments.ToArray());
    }

    private CommandResult Execute(string command, string[] args)
    {
        // Input made only of quotes ("") parses to no command at all.
        if (string.IsNullOrEmpty(command))
        {
            return CommandResult.Unknown;
        }

        // An empty line or a '#' comment is not a call, so it is not worth an audit entry.
        if (_gateway is null || string.IsNullOrWhiteSpace(command) || command.StartsWith('#'))
        {
            return _commandRunner.Run(command.ToLower(), args) ?? CommandResult.Unknown;
        }

        // Normally the caller is the console. When a command drives this console ('load' runs a script
        // through it), the lines belong to whoever called that command.
        var caller = CommandContext.Current?.Caller ?? CommandCaller.Console;

        return _gateway.Invoke(caller, command.ToLower(), args) ?? CommandResult.Unknown;
    }

    private string ReadLine()
    {
        var keyHandler = new ConsoleKeyHandler(_sdkHistory.CommandHistory);

        ConsoleHelper.WriteEmbeddedColor(_prompt);
        keyHandler.Completer = CompleteCommandName;

        while (true)
        {
            var keyInfo = Console.ReadKey(true);
            if (keyInfo.Key == ConsoleKey.Enter)
            {
                break;
            }

            keyHandler.Handle(keyInfo);
        }

        var text = keyHandler.GetText();

        if (string.IsNullOrWhiteSpace(text))
        {
            text = "";
        }
        else
        {
            AddToHistory(text);
        }

        return text;
    }

    // Tab completion: the command names that start with what was typed so far.
    private string[] CompleteCommandName(string typed)
    {
        return CommandCompletion.Complete(typed, _registry.Commands.Select(command => command.Name));
    }

    private void Call(string input)
    {
        if (input is null || input.Length <= 0)
        {
            Console.WriteLine();
            return;
        }

        var timer = new Stopwatch();
        timer.Start();

        var (command, arguments) = Parse(input);
        Console.WriteLine();

        var response = Execute(command, arguments);

        timer.Stop();

        var statusColor = response.Status switch
        {
            CommandStatus.Success => "green",
            CommandStatus.Failure => "red",
            _ => "yellow"
        };

        _prompt = string.Format(_promptConfiguration.Prompt, statusColor, timer.ElapsedMilliseconds / 1000f);

        Show(response);
    }

    // A result has text for people and data for programs. The console shows the text; when a command
    // returned only data, it shows that as JSON.
    private static void Show(CommandResult response)
    {
        if (response.Message is not null)
        {
            ConsoleHelper.WriteEmbeddedColorLine(response.Message);
            return;
        }

        if (response.Data is null)
        {
            return;
        }

        if (response.Data is string text)
        {
            ConsoleHelper.WriteEmbeddedColorLine(text);
            return;
        }

        var json = JsonConvert.SerializeObject(response.Data);
        var prettifiedJson = ColorizeJson(json);

        ConsoleHelper.WriteEmbeddedColorLine(prettifiedJson);
    }

    // From https://stackoverflow.com/questions/298830/split-string-containing-command-line-parameters-into-string-in-c-sharp
    private static IEnumerable<string> Split(string str, Func<char, bool> controller)
    {
        var nextPiece = 0;

        for (var c = 0; c < str.Length; c++)
        {
            if (!controller(str[c]))
            {
                continue;
            }

            yield return str[nextPiece..c];
            nextPiece = c + 1;
        }

        yield return str[nextPiece..];
    }

    // From https://stackoverflow.com/questions/298830/split-string-containing-command-line-parameters-into-string-in-c-sharp
    private static string TrimMatchingQuotes(string input, char quote)
    {
        if (input.Length >= 2 &&
            input[0] == quote && input[^1] == quote)
        {
            return input[1..^1];
        }

        return input;
    }

    private void AddToHistory(string input)
    {
        _sdkHistory.CommandHistory.Add(input);
        _configurationManager.Add(_sdkHistory);
    }

    private static string ColorizeJson(string json)
    {
        var stringBuilder = new StringBuilder(json);

        stringBuilder.Replace(@"\n", "\n");

        // TODO: Add syntax highlighting for json.

        return stringBuilder.ToString();
    }
}