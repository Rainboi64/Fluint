//
// SetCopySettings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

/// <summary>Says what the scripts in a copy of a prefab do differently from the prefab.</summary>
public sealed record SetCopySettingsRequest
{
    [Description("Names or ids of copies of prefabs; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Values to set, such as {\"Speed\":2}; the others stay. A name counts for every script in the copy that has such a setting, \"leaf/Speed\" only for the object leaf in it.")]
    public PropertyMap Set
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Names of settings that go back to what the prefab says.")]
    public IReadOnlyList<string> Unset
    {
        get;
        init;
    } = [];
}

public sealed class SetCopySettings(ILevelScripts? scripts = null) : LevelOperation<SetCopySettingsRequest>
{
    public override string Name => "set_copy_settings";

    public override string Description => "Gives copies of a prefab their own values for the settings of the scripts in it, for example a door that opens faster than the others. The prefab stays as it is.";

    protected override void Execute(SetCopySettingsRequest request, IEditContext context)
    {
        var document = context.Document;
        foreach (var entity in context.FindAll(request.Objects))
        {
            if (document.KindOf(entity) != LevelObjectKind.Copy)
            {
                throw new LevelEditException("not_a_copy", $"{document.NameOf(entity)} is no copy of a prefab.", "set_script changes the settings of the scripts that an object has itself.");
            }

            var inside = ScriptEdits.Need(scripts).SettingsOf(document, entity).Where(setting => setting.Object.Length > 0).ToList();
            var set = ScriptEdits.Pointed(context, request.Set, name => inside.Exists(setting => setting.Variable.Type == ScriptTypes.Block.Name && (setting.Variable.Name == name || $"{setting.Object}/{setting.Variable.Name}" == name)));
            foreach (var (name, json) in set)
            {
                var meant = inside.FindAll(setting => setting.Variable.Name == name || $"{setting.Object}/{setting.Variable.Name}" == name);
                if (meant.Count == 0)
                {
                    var known = inside.Select(setting => setting.Variable.Name).Distinct().Order(System.StringComparer.Ordinal).ToList();
                    throw new LevelEditException("no_setting", $"No script in {document.NameOf(entity)} has a setting \"{name}\".", known.Count == 0 ? "They have none." : $"There are {string.Join(", ", known)}.");
                }

                foreach (var setting in meant.DistinctBy(setting => setting.Script))
                {
                    scripts!.Check(setting.Script, PropertyMap.Empty.With(setting.Variable.Name, json));
                }
            }

            document.Registry.TryGet<CopySettings>(entity, out var before);
            var values = ScriptEdits.Change(before.Values, set, request.Unset);
            if (values.Count == 0)
            {
                context.Remove<CopySettings>(entity);
            }
            else
            {
                context.Set(entity, new CopySettings(values));
            }
        }
    }
}
