//
// DragStart.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Editor.Map.Tools;

/// <summary>The moment a drag begins. In a shared level this is also when the selection becomes the person's alone.</summary>
internal static class DragStart
{
    /// <summary>Opens the transaction and holds the selection. False when it cannot be; the line at the bottom then says why.</summary>
    public static bool Begin(IMapContext context, string label)
    {
        try
        {
            context.Editor.Begin(context.Session, label, context.Session.Selection.Objects);
            return true;
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", true);
            return false;
        }
    }
}
