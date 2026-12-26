//
// PropertyBoxes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>What the boxes do that point at something and read and set its properties. They are no boxes of a module, because their pins depend on the property.</summary>
internal static class PropertyBoxes
{
    public static readonly ScriptInput[] ItemInputs =
    [
        new("id", ScriptTypes.Text.Name, "Which one. Dragging it here writes this."), new("name", ScriptTypes.Text.Name, "What it was called then. It counts where nothing has the id.")
    ];

    public static readonly ScriptBoxInfo Info = new(ScriptKinds.Item, "Something of the level or the prefab that you point at. In every copy of a prefab it is the one of that copy.", ItemInputs, [new ScriptPin("item", ScriptTypes.Block.Name)], [], true, true);

    public static ScriptBlock Item(IScript script, int index)
    {
        return ((ScriptFrame)script).ItemAt(index);
    }

    public static T Get<T>(IScript script, ScriptBlock item, T otherwise, string property)
    {
        return script.Get(item, property, otherwise);
    }

    public static void Set<T>(IScript script, ScriptBlock item, T to, string property)
    {
        script.Change.Set(item, property, to);
    }
}
