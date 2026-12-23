// 
// Language.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.Commands;
using Fluint.Layer.Localization;

namespace Fluint.Localization.Base;

[Command("language", "Works with the translation records: 'load' switches the active language (one without translations " +
                     "shows English), 'fetch' reads a record, 'record' writes one to the active language's file.",
    Access = CommandAccess.Write)]
public class Language : Command<Language.Arguments>
{
    public enum Action
    {
        Record,
        Load,
        Fetch
    }

    private readonly ILocalizationManager _localizationManager;

    public Language(ILocalizationManager localizationManager)
    {
        _localizationManager = localizationManager;
    }

    public override CommandResult Run(Arguments arguments)
    {
        switch (arguments.Action)
        {
            case Action.Record:
                if (arguments.Value is null)
                {
                    return CommandResult.Error("'language record' needs the record's text: language record <name> <value>");
                }

                // The questions that only a person may answer. An agent must not be able to write "Allow" on the other button.
                if (arguments.Name.StartsWith("approval.", System.StringComparison.OrdinalIgnoreCase)
                    && CommandContext.Current?.Caller.Kind == CommandCallerKind.Agent)
                {
                    return CommandResult.Error("The texts of approval questions can only be changed by the person, in Fluint's own console.");
                }

                _localizationManager.CreateRecord(arguments.Name, arguments.Value);
                return CommandResult.Success;

            case Action.Load:
                try
                {
                    _localizationManager.ActiveLanguage = arguments.Name;
                }
                catch (System.ArgumentException exception)
                {
                    return CommandResult.Error(exception.Message);
                }

                return CommandResult.Ok(new { active_language = _localizationManager.ActiveLanguage });

            default:
                var text = _localizationManager.Fetch(arguments.Name);
                return CommandResult.Ok(new { name = arguments.Name, value = text }, text);
        }
    }

    public sealed class Arguments
    {
        [Parameter("What to do.")]
        public required Action Action
        {
            get;
            init;
        }

        [Parameter("For 'load': the language's abbreviation. For 'fetch' and 'record': the record's name.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("For 'record': the text to store.")]
        public string Value
        {
            get;
            init;
        }
    }
}
