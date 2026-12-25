//
// GivenSettings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>The values that somebody gives the settings of a script.</summary>
internal static class GivenSettings
{
    /// <summary>What was set from outside has to fit, before anything is started.</summary>
    public static void Check(string path, PropertyMap settings, ScriptDocument script)
    {
        foreach (var (name, json) in settings)
        {
            if (ScriptSettings.ProblemWith(path, script, name, json) is { } problem)
            {
                throw problem;
            }
        }
    }

    /// <summary>What counts for a script: what the object says, and over that what the copies around it say, the outermost last.</summary>
    public static PropertyMap Of(StageActor actor, ObjectScript script, ScriptDocument document)
    {
        var settings = script.Settings;
        var steps = actor.Name.Split('/');
        for (var i = actor.Links.Length - 1; i >= 0; i--)
        {
            if (actor.Links[i] is not var (source, entity) || !source.Registry.TryGet<CopySettings>(entity, out var own))
            {
                continue;
            }

            var inside = string.Join('/', steps.Skip(i + 1));
            foreach (var variable in document.Variables.Where(variable => variable.IsSetting))
            {
                if ((own.Values[$"{inside}/{variable.Name}"] ?? own.Values[variable.Name]) is { } value)
                {
                    settings = settings.With(variable.Name, value);
                }
            }
        }

        return settings;
    }
}
