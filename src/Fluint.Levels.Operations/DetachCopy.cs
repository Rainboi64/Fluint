//
// DetachCopy.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Operations;

/// <summary>Turns copies of prefabs into normal objects.</summary>
public sealed record DetachCopyRequest
{
    [Description("Names or ids of copies. A group stands for the copies in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class DetachCopy(ILevelScripts? scripts = null) : LevelOperation<DetachCopyRequest>
{
    public override string Name => "detach_copy";

    public override string Description =>
        "Turns copies of prefabs into normal objects that can be edited one by one. A copy becomes a group with the same name; it no longer changes when the prefab does. Copies inside it stay copies.";

    protected override void Execute(DetachCopyRequest request, IEditContext context)
    {
        var document = context.Document;
        var copies = context.FindMembers(request.Objects).Where(entity => document.KindOf(entity) == LevelObjectKind.Copy).ToList();
        if (copies.Count == 0)
        {
            throw new LevelEditException("not_a_copy", $"There is no copy of a prefab in {string.Join(", ", request.Objects)}.",
                "Everything there is a normal object already.");
        }

        foreach (var copy in copies)
        {
            Detach(context, copy);
        }
    }

    // What the scripts in the copy do differently from the prefab.
    private List<ActorSetting> SettingsOf(IEditContext context, Entity copy)
    {
        if (!context.Document.Registry.Has<CopySettings>(copy))
        {
            return [];
        }

        var settings = (scripts ?? throw new LevelEditException("no_scripts", $"{context.Document.NameOf(copy)} has its own settings for scripts, and the module that knows them is not loaded."))
            .SettingsOf(context.Document, copy).Where(setting => setting is { IsOwn: true, Object.Length: > 0, Value: not null }).ToList();
        context.Remove<CopySettings>(copy);
        return settings;
    }

    // Each part has them itself from now on, and a copy in it says them for what is inside of that.
    private static void Keep(IEditContext context, Entity entity, string name, List<ActorSetting> settings)
    {
        var registry = context.Document.Registry;
        foreach (var setting in settings.Where(setting => setting.Object == name && registry.Has<ObjectScripts>(entity)))
        {
            registry.TryGet<ObjectScripts>(entity, out var own);
            var script = own.Items[setting.Number];
            context.Set(entity, new ObjectScripts(own.Items.SetItem(setting.Number, script with { Settings = script.Settings.With(setting.Variable.Name, setting.Value!) })));
        }

        foreach (var setting in settings.Where(setting => setting.Object.StartsWith($"{name}/", StringComparison.Ordinal)))
        {
            registry.TryGet<CopySettings>(entity, out var inside);
            context.Set(entity, new CopySettings(inside.Values.With($"{setting.Object[(name.Length + 1)..]}/{setting.Variable.Name}", setting.Value!)));
        }
    }

    private void Detach(IEditContext context, Entity copy)
    {
        var document = context.Document;
        var registry = document.Registry;
        var (name, pose, content) = (document.NameOf(copy), document.PoseOf(copy), document.ContentOf(copy)!);
        if (content.Source is not { } source)
        {
            throw new LevelEditException("unusable_prefab", $"{name} cannot be detached. {content.Problem}", "Bring the prefab back first, or delete the copy.");
        }

        registry.TryGet<PrefabLink>(copy, out var link);
        var mirrors = link.Factor.X * link.Factor.Y * link.Factor.Z < 0;
        var isLoose = registry.Has<Loose>(copy); // It is one piece and stays that.
        var isOnLayer = registry.TryGet<OnLayer>(copy, out var layer);
        var settings = SettingsOf(context, copy);
        var parts = source.Objects().Where(entity => source.KindOf(entity) != LevelObjectKind.Layer).ToList();
        KeepColors(context, content);
        context.Remove<PrefabLink>(copy);

        // A prefab of a single thing becomes that thing. A group with one member would only be in the way.
        var isSingle = parts.Count == 1 && source.KindOf(parts[0]) != LevelObjectKind.Group;
        var around = isSingle ? null : AroundAll();
        if (!isSingle)
        {
            context.Remove<Pose>(copy);
            context.Set(copy, new GroupMarker());
        }

        var ids = new Dictionary<StableId, Entity>();
        foreach (var part in parts)
        {
            if (part == around)
            {
                ids.Add(source.IdOf(part), copy);
                continue;
            }

            var entity = isSingle ? copy : NewPart(document.IdOf(copy), $"{name}.{source.NameOf(part)}");
            ids.Add(source.IdOf(part), entity);
            Fill(entity, part);
            Keep(context, entity, source.NameOf(part), settings);
        }

        foreach (var part in parts)
        {
            if (part != around && source.KindOf(part) != LevelObjectKind.Joint && source.GroupOf(part) is { } group)
            {
                context.Set(ids[source.IdOf(part)], new GroupMember(document.IdOf(ids[source.IdOf(group)])));
            }
        }

        var copied = ids.ToDictionary(pair => pair.Key, pair => document.IdOf(pair.Value));
        foreach (var entity in ids.Values)
        {
            context.MapOn(entity, copied);
        }

        context.KeepTogether(copied);

        // A group with everything in it, such as one that falls as one piece, becomes the group that the copy becomes. When more than its mark is on it, it stays a part.
        Entity? AroundAll()
        {
            var outer = parts.Where(part => source.KindOf(part) != LevelObjectKind.Joint && source.GroupOf(part) == null).ToList();
            return outer is [var one] && source.KindOf(one) == LevelObjectKind.Group && isLoose && !source.Registry.Has<HiddenMarker>(one) && !source.Registry.Has<ObjectScripts>(one)
                ? one : null;
        }

        Entity NewPart(StableId group, string wanted)
        {
            var entity = context.Create(context.FreeName(wanted.Length <= 90 ? wanted : wanted[..90]), "part");
            context.Set(entity, new GroupMember(group));
            if (isOnLayer)
            {
                context.Set(entity, layer);
            }
            else
            {
                context.Remove<OnLayer>(entity);
            }

            return entity;
        }

        void Fill(Entity entity, Entity part)
        {
            var kind = source.KindOf(part);
            foreach (var component in source.Registry.GetComponents(part))
            {
                if (component.Value is not (ObjectName or GroupMember or OnLayer or Pose or SolidShape or PrefabLink or HiddenMarker)
                    && !(isLoose && component.Value is Loose))
                {
                    registry.Apply(Change.ComponentAdded(document.IdOf(entity), component.TypeName, component.Value));
                }
            }

            // Its layer does not come along, so what the layer hid is hidden by itself.
            if (source.Registry.Has<HiddenMarker>(part) || (source.LayerOf(part) is { } of && source.IsHidden(of)))
            {
                context.Set(entity, new HiddenMarker());
            }

            if (kind == LevelObjectKind.Copy)
            {
                FillCopy(entity, part);
            }
            else if (source.TryGetSolid(part, out var solid))
            {
                var place = source.PoseOf(part);
                FillSolid(entity, solid, place, place);
            }
            else if (link.Size != null && source.Registry.TryGet<Repeat>(part, out var repeat))
            {
                var (frame, numbers) = Repeats.Map(source.PoseOf(part), repeat, Stretch, mirrors);
                context.Set(entity, pose.ToWorld(frame));
                context.Set(entity, numbers);
            }
            else if (source.Registry.TryGet<Pose>(part, out var place))
            {
                context.Set(entity, pose.ToWorld(place with { Position = Stretch(place.Position).ToVector3() }));
            }
        }

        void FillSolid(Entity entity, Solid solid, Pose place, Pose texturePose)
        {
            var (shape, stretched) = link.Size != null ? solid.Map(place, Stretch, mirrors) : (solid, place);
            var world = pose.ToWorld(stretched);
            context.Set(entity, world);
            context.Set(entity, new SolidShape(shape.KeepTextures(texturePose == place ? stretched : texturePose, world)));
        }

        void FillCopy(Entity entity, Entity part)
        {
            source.Registry.TryGet<PrefabLink>(part, out var inner);
            if (CopyMapping.TryMap(source.PoseOf(part), inner.Factor, point => pose.ToWorld(Stretch(point)), out var place, out var factor)
                && LevelPrefabs.IsUsable(factor))
            {
                context.Set(entity, place);
                context.Set(entity, inner.WithFactor(factor));
                return;
            }

            // A turned copy in a stretched one is crooked, and no copy can be. Its blocks can.
            context.Warn($"{document.NameOf(entity)} is no copy of \"{inner.Path}\" any more, because it was turned and stretched. It became normal objects.");
            context.Set(entity, new GroupMarker());
            foreach (var piece in source.PiecesOf(part, true).Where(piece => !piece.IsPlaceholder))
            {
                var made = NewPart(document.IdOf(entity), $"{document.NameOf(entity)}.{piece.Name[(piece.Name.IndexOf('/') + 1)..].Replace('/', '.')}");
                if (piece.Role is { } role)
                {
                    context.Set(made, role);
                }

                if (piece.IsHidden)
                {
                    context.Set(made, new HiddenMarker());
                }

                if (piece.Solid is { } solid)
                {
                    FillSolid(made, solid, piece.Pose, piece.TexturePose);
                }
                else
                {
                    context.Set(made, pose.ToWorld(piece.Pose with { Position = Stretch(piece.Pose.Position).ToVector3() }));
                }
            }
        }

        Double3 Stretch(Double3 point)
        {
            return new Double3(point.X * link.Factor.X, point.Y * link.Factor.Y, point.Z * link.Factor.Z);
        }
    }

    // The colours that came with the prefab would be gone together with the last copy.
    private static void KeepColors(IEditContext context, PrefabContent content)
    {
        var materials = content.Pieces.Where(piece => piece.Solid != null && !piece.IsPlaceholder).SelectMany(piece => piece.Solid!.Faces)
            .Select(face => face.Material).Distinct().Order(StringComparer.Ordinal);
        foreach (var material in materials)
        {
            if (context.Document.MaterialEntry(material) == null && context.Document.ColorSetFor(material) is { } color)
            {
                context.Set(context.CreateSetting(), new MaterialLook(material, color.ToString()));
            }
        }
    }
}
