//
// SecretRemove.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;

namespace Fluint.Secrets;

/// <remarks>There is no command to set one: what is typed into a console stays in its history. And none to read one, for nobody.</remarks>
[Command("secret-remove", "Forgets a key that was typed into Fluint, such as claude.api-key. For the person only.", Access = CommandAccess.Write, Restricted = true)]
public sealed class SecretRemove(ISecrets? secrets = null) : Command<SecretRemove.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        if (secrets == null)
        {
            return CommandResult.Error("This program cannot keep keys.");
        }

        try
        {
            var isThere = secrets.Has(arguments.Name);
            secrets.Remove(arguments.Name);
            return CommandResult.Text(isThere ? $"{arguments.Name} is forgotten." : $"There is no {arguments.Name}.");
        }
        catch (LevelEditException exception)
        {
            return CommandResult.Error(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}");
        }
    }

    public sealed class Arguments
    {
        [Parameter("The name of the key.")]
        public required string Name
        {
            get;
            init;
        }
    }
}
