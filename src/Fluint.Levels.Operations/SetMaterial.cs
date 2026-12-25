//
// SetMaterial.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Gives faces a material.</summary>
public sealed record SetMaterialRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The material's name.")]
    public required string Material
    {
        get;
        init;
    }

    [Description("Face ids, directions (\"up\", \"north\" ...) or \"all\".")]
    public FaceSelector Faces
    {
        get;
        init;
    } = FaceSelector.All;
}

public sealed class SetMaterial : LevelOperation<SetMaterialRequest>
{
    public override string Name => "set_material";

    public override string Description =>
        "Gives faces of solids a material, by name, or a surface.";

    protected override void Execute(SetMaterialRequest request, IEditContext context)
    {
        var members = context.FindMembers(request.Objects);
        var surfaces = members.Where(entity => context.Document.KindOf(entity) == LevelObjectKind.Surface).ToList();
        foreach (var entity in surfaces)
        {
            context.Set(entity, context.Document.Registry.Get<HeightSurface>(entity) with { Material = request.Material });
        }

        if (surfaces.Count == members.Count)
        {
            return;
        }

        foreach (var entity in context.FindSolids(request.Objects))
        {
            var faces = context.FindFaces(entity, request.Faces);
            context.Set(entity, new SolidShape(context.SolidOf(entity).WithFaces(face =>
                faces.Contains(face.Id) ? face with { Material = request.Material } : face)));
        }
    }
}
