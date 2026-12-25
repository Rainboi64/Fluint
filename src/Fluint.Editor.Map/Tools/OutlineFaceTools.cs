//
// OutlineFaceTools.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     In Edit mode: hands the picked face to an <see cref="OutlineTool" />, or the next one that is clicked. A new block comes of it, so
///     Edit mode ends.
/// </summary>
public abstract class OutlineFaceTool(string tool) : IMapTool
{
    public string Id => $"{tool}_face";

    public abstract string Title
    {
        get;
    }

    public abstract PanelIcon Icon
    {
        get;
    }

    PanelIcon? IMapTool.Icon => Icon;

    public abstract Key Shortcut
    {
        get;
    }

    public abstract int Order
    {
        get;
    }

    public bool IsForElements => true;

    public abstract string Hint(IMapContext context);

    public void Update(IMapContext context, InputFrame input)
    {
        var selection = context.Session.Selection;
        if (selection is { Objects: [var block], Faces: [var only] })
        {
            OutlineTool.Begin(context, tool, block, only);
            return;
        }

        if (MapKeys.Of(context).IsPressed(input, MapKeys.Cancel, true))
        {
            context.State.ElementTool = ElementTool.ToolId;
            input.ConsumeAll();
            return;
        }

        if (!context.HasPointer || !input.MouseAvailable || context.PickElements(input.Pointer, ElementKind.Faces) is not [var hit, ..])
        {
            return;
        }

        context.HoveredElements = hit.Elements;
        if (input.IsMouseButtonJustPressed(MouseButton.Left) && selection.Objects is [var edited])
        {
            input.ConsumeMouse();
            OutlineTool.Begin(context, tool, edited, hit.Elements.First().A);
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
    }

    public void Cancel(IMapContext context)
    {
    }
}

public sealed class SpinFaceTool(ILocalizationManager? texts = null) : OutlineFaceTool(SpinTool.ToolId)
{
    public override string Title => texts.Text("spin.face.tool", "Spin a face");

    public override PanelIcon Icon => OutlineIcons.Spin;

    public override Key Shortcut => Key.O;

    public override int Order => 12;

    public override string Hint(IMapContext context)
    {
        return texts.Text("spin.face.hint", "Click the face that will turn around an axis   {0}: give up", MapKeys.Of(context).NameOf(MapKeys.Cancel));
    }
}

public sealed class FollowFaceTool(ILocalizationManager? texts = null) : OutlineFaceTool(FollowTool.ToolId)
{
    public override string Title => texts.Text("follow.face.tool", "Pull a face along a line");

    public override PanelIcon Icon => OutlineIcons.Follow;

    public override Key Shortcut => Key.U;

    public override int Order => 14;

    public override string Hint(IMapContext context)
    {
        return texts.Text("follow.face.hint", "Click the face that will go along a line   {0}: give up", MapKeys.Of(context).NameOf(MapKeys.Cancel));
    }
}
