//
// SetMaterialColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed record SetMaterialColorRequest
{
    [Description("The material's name.")]
    public required string Material
    {
        get;
        init;
    }

    [Description("\"#rrggbb\", for example \"#7fa650\". \"\" goes back to the colour that is guessed from the name.")]
    public required string Color
    {
        get;
        init;
    }
}

public sealed class SetMaterialColor : LevelOperation<SetMaterialColorRequest>
{
    public override string Name => "set_material_color";

    public override string Description =>
        "Sets the colour a material is shown and exported with. Saved in the project. Without it, names like \"grass\" or \"dark wood\" have a sensible colour already.";

    protected override void Execute(SetMaterialColorRequest request, IEditContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Material))
        {
            throw new LevelEditException("invalid_name", "The name of the material is empty.");
        }

        var existing = context.Document.MaterialEntry(request.Material);
        if (request.Color == "")
        {
            if (existing is { } entry)
            {
                context.Delete(entry);
            }

            return;
        }

        if (!MaterialColor.TryParse(request.Color, out var color))
        {
            throw new LevelEditException("invalid_color", $"\"{request.Color}\" is not a colour.", "Write it like \"#7fa650\": red, green, blue.");
        }

        context.Set(existing ?? context.CreateSetting(), new MaterialLook(request.Material, color.ToString()));
    }
}
