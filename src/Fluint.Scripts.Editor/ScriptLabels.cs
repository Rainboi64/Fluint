//
// ScriptLabels.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Editor;

/// <summary>What a step in the history is called.</summary>
internal static class ScriptLabels
{
    public static string Of(IReadOnlyList<ScriptChange> changes)
    {
        return changes switch
        {
            [var one] => Of(one),
            [AddScriptBox add, ..] when changes.Skip(1).All(change => change is ConnectScript) => Of(add),
            _ when changes.All(change => change is MoveScriptBox or SetScriptNote) => $"Move {changes.Count} boxes",
            _ when changes.All(change => change is RemoveScriptBox or RemoveScriptNote) => $"Remove {changes.Count} boxes",
            _ when changes.All(change => change is AddScriptBox or ConnectScript or AddScriptNote) && changes.Count(change => change is AddScriptBox) is > 0 and var added => $"Add {added} boxes",
            _ => $"{changes.Count} changes"
        };
    }

    private static string Of(ScriptChange change)
    {
        return change switch
        {
            AddScriptBox add => $"Add \"{add.Name ?? add.Box}\"",
            RemoveScriptBox remove => $"Remove \"{remove.Name}\"",
            MoveScriptBox move => $"Move \"{move.Name}\"",
            RenameScriptBox rename => $"Rename \"{rename.Name}\" to \"{rename.To}\"",
            SetScriptBox set => $"Set {string.Join(", ", (set.Set ?? PropertyMap.Empty).Select(value => value.Key).Concat(set.Unset ?? []))} of \"{set.Name}\"",
            ConnectScript connect => $"Connect {connect.From} to {connect.To}",
            CutScript cut => $"Cut {cut.From} from {cut.To}",
            AddScriptVariable add => $"Add the variable \"{add.Name}\"",
            SetScriptVariable set => $"Change the variable \"{set.Name}\"",
            RenameScriptVariable rename => $"Rename the variable \"{rename.Name}\" to \"{rename.To}\"",
            RemoveScriptVariable remove => $"Remove the variable \"{remove.Name}\"",
            AddScriptFunction add => $"Add the function \"{add.Name}\"",
            SetScriptFunction set => $"Change the function \"{set.Name}\"",
            RenameScriptFunction rename => $"Rename the function \"{rename.Name}\" to \"{rename.To}\"",
            RenameScriptPin rename => $"Rename \"{rename.Name}\" of \"{rename.Function}\" to \"{rename.To}\"",
            RemoveScriptFunction remove => $"Remove the function \"{remove.Name}\"",
            GatherScript gather => $"Make the function \"{gather.Into}\"",
            AddScriptNote => "Add a comment",
            SetScriptNote { Text: null } => "Move a comment",
            SetScriptNote => "Change a comment",
            RemoveScriptNote => "Remove a comment",
            SetScript => "Change the script",
            TidyScript => "Tidy up",
            PasteScript paste => $"Paste {paste.Piece.Boxes.Length + paste.Piece.Notes.Length}",
            _ => "Change"
        };
    }
}
