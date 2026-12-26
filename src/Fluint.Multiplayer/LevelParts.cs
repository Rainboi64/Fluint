//
// LevelParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Multiplayer;

/// <summary>What happens to one component: from the value the author saw to the new one.</summary>
/// <param name="Name">The component's name.</param>
/// <param name="Was">The fingerprint of the value before, or null when there was none.</param>
/// <param name="Value">The new value, or null when it is removed. A <see cref="RawText" /> for a type nobody here knows.</param>
/// <param name="Text">The new value as JSON.</param>
internal sealed record PartEdit(string Name, string? Was, object? Value, string? Text)
{
    public bool ChangesNothing => Text == null ? Was == null : Was == LevelParts.Fingerprint(Text);
}

/// <summary>What happens to one object.</summary>
internal sealed record ObjectEdit(StableId Id, bool Created, bool Deleted, IReadOnlyList<PartEdit> Parts)
{
    public WireObject ToWire()
    {
        return new WireObject(Id, Parts.ToDictionary(part => part.Name,
            part => new WirePart(part.Was, part.Text is { } text ? new RawText(text) : null)), Created, Deleted);
    }

    /// <summary>For the others, who need to know only the result.</summary>
    public WireObject ToResult()
    {
        return new WireObject(Id, Deleted ? [] : Parts.ToDictionary(part => part.Name,
            part => new WirePart(null, part.Text is { } text ? new RawText(text) : null)), Created, Deleted);
    }
}

/// <summary>
///     Levels as names and values: the form in which they travel. A component of a type this version does not know is
///     kept as its text, in the same way as when a level is read from a file.
/// </summary>
internal static class LevelParts
{
    private static readonly string Unknown = ComponentTypes.TryGetName(typeof(UnknownComponents), out var name) ? name : "fluint.unknown";

    // ---------------------------------------------------------------------------------------------------------
    // Registry and values
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Everything an object has, or null when it does not exist.</summary>
    public static SortedDictionary<string, object>? Read(Registry registry, StableId id)
    {
        if (!registry.TryGetEntity(id, out var entity))
        {
            return null;
        }

        var parts = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var record in registry.GetComponents(entity))
        {
            foreach (var (name, value) in Expand(record.TypeName, record.Value))
            {
                parts.TryAdd(name, value);
            }
        }

        return parts;
    }

    /// <summary>Makes a component have this value, or removes it.</summary>
    public static void Set(Registry registry, StableId id, string name, object? value)
    {
        if (!registry.TryGetEntity(id, out var entity))
        {
            return;
        }

        if (IsKnown(name, out _))
        {
            if (value != null)
            {
                registry.Apply(Change.ComponentAdded(id, name, value));
            }
            else if (registry.GetComponents(entity).FirstOrDefault(record => record.TypeName == name).Value is { } old)
            {
                registry.Apply(Change.ComponentRemoved(id, name, old));
            }

            return;
        }

        var values = registry.TryGet<UnknownComponents>(entity, out var unknown) ? unknown.Values : PropertyMap.Empty;
        values = value is RawText raw ? values.With(name, raw.Text) : values.Without(name);
        if (values.Count > 0)
        {
            registry.Set(entity, new UnknownComponents(values));
        }
        else
        {
            registry.Remove<UnknownComponents>(entity);
        }
    }

    public static void Apply(Registry registry, ObjectEdit edit)
    {
        if (edit.Deleted)
        {
            registry.Apply(Change.EntityDestroyed(edit.Id));
            return;
        }

        if (edit.Created)
        {
            registry.Apply(Change.EntityCreated(edit.Id));
        }

        foreach (var part in edit.Parts)
        {
            Set(registry, edit.Id, part.Name, part.Value);
        }
    }

    /// <summary>The same for an object that is only a list of values. Null means that it does not exist.</summary>
    public static SortedDictionary<string, object>? Apply(SortedDictionary<string, object>? parts, ObjectEdit edit)
    {
        if (edit.Deleted)
        {
            return null;
        }

        if (edit.Created)
        {
            parts ??= new SortedDictionary<string, object>(StringComparer.Ordinal);
        }

        if (parts == null)
        {
            return null; // Somebody deleted it. The host will say so.
        }

        foreach (var part in edit.Parts)
        {
            if (part.Value == null)
            {
                parts.Remove(part.Name);
            }
            else
            {
                parts[part.Name] = part.Value;
            }
        }

        return parts;
    }

    /// <summary>Makes an object in the registry be exactly this. Returns whether anything was different.</summary>
    public static bool Make(Registry registry, StableId id, SortedDictionary<string, object>? wanted)
    {
        var present = Read(registry, id);
        if (wanted == null)
        {
            if (present != null)
            {
                registry.Apply(Change.EntityDestroyed(id));
            }

            return present != null;
        }

        if (present == null)
        {
            registry.Apply(Change.EntityCreated(id));
        }

        var isDifferent = present == null;
        foreach (var name in (present?.Keys ?? Enumerable.Empty<string>()).Where(name => !wanted.ContainsKey(name)).ToList())
        {
            Set(registry, id, name, null);
            isDifferent = true;
        }

        foreach (var (name, value) in wanted)
        {
            if (present == null || !present.TryGetValue(name, out var old) || !IsSame(old, value))
            {
                Set(registry, id, name, value);
                isDifferent = true;
            }
        }

        return isDifferent;
    }

    public static string TextOf(object value)
    {
        return value is RawText raw ? raw.Text : LevelJson.Serialize(value);
    }

    /// <summary>A short stand-in for a value. Two values have the same one only if their text is the same.</summary>
    public static string Fingerprint(string text)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        return Convert.ToHexStringLower(hash[..12]);
    }

    // 0 and -0 are equal as numbers but not in a file, and all copies have to end up the same to the last byte.
    private static bool IsSame(object a, object b)
    {
        return ReferenceEquals(a, b) || (a.Equals(b) && TextOf(a) == TextOf(b));
    }

    private static bool IsKnown(string name, out Type type)
    {
        return ComponentTypes.TryGetType(name, out type!) && type.Assembly == typeof(LevelDocument).Assembly
                                                          && type != typeof(UnknownComponents);
    }

    public static IEnumerable<(string Name, object Value)> Expand(string type, object value)
    {
        if (value is UnknownComponents unknown)
        {
            return unknown.Values.Select(pair => (pair.Key, (object)new RawText(pair.Value)));
        }

        return [(type, IsKnown(type, out _) ? value : new RawText(LevelJson.Serialize(value)))];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Edits
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The net effect of changes that were made in this program.</summary>
    public static List<ObjectEdit> FromChanges(IEnumerable<Change> changes)
    {
        var edits = new List<ObjectEdit>();
        foreach (var entity in EntityChanges.Group(changes))
        {
            if (entity is { Before: false, After: false })
            {
                continue;
            }

            var parts = new List<PartEdit>();
            foreach (var (type, (old, current)) in entity.Components)
            {
                var before = Values(type, old);
                var after = Values(type, current);
                foreach (var name in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
                {
                    var value = entity.After ? after.GetValueOrDefault(name) : null;
                    var was = entity.Before && before.TryGetValue(name, out var former) ? Fingerprint(TextOf(former)) : null;
                    parts.Add(new PartEdit(name, was, value, value == null ? null : TextOf(value)));
                }
            }

            Add(edits, new ObjectEdit(entity.Id, !entity.Before, !entity.After, parts));
        }

        return edits;

        static Dictionary<string, object> Values(string type, object? value)
        {
            return value == null ? [] : Expand(type, value).ToDictionary(part => part.Name, part => part.Value);
        }
    }

    /// <summary>Two edits, one after the other, as one.</summary>
    public static List<ObjectEdit> Fold(IReadOnlyList<ObjectEdit> first, IReadOnlyList<ObjectEdit> second)
    {
        var later = second.ToDictionary(edit => edit.Id);
        var result = new List<ObjectEdit>();
        foreach (var edit in first)
        {
            if (!later.Remove(edit.Id, out var next))
            {
                result.Add(edit);
            }
            else if (!edit.Created || !next.Deleted)
            {
                Add(result, Fold(edit, next));
            }
        }

        result.AddRange(second.Where(edit => later.ContainsKey(edit.Id)));
        return result;
    }

    private static ObjectEdit Fold(ObjectEdit first, ObjectEdit second)
    {
        var parts = new SortedDictionary<string, PartEdit>(StringComparer.Ordinal);
        foreach (var part in first.Parts)
        {
            // What a deleted object had is gone, unless the second edit brings it back.
            parts[part.Name] = second.Deleted ? part with { Value = null, Text = null } : part;
        }

        foreach (var part in second.Parts)
        {
            parts[part.Name] = parts.TryGetValue(part.Name, out var before) ? part with { Was = before.Was } : part;
        }

        // Deleted and brought back is the same object, only changed.
        return new ObjectEdit(first.Id, first.Created, second.Deleted, [.. parts.Values]);
    }

    private static void Add(List<ObjectEdit> edits, ObjectEdit edit)
    {
        var parts = edit.Parts.Where(part => !part.ChangesNothing).ToList();
        if (edit.Created || edit.Deleted || parts.Count > 0)
        {
            edits.Add(edit with { Parts = parts });
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What arrives
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Turns text into values, away from the main thread.</summary>
    /// <param name="objects">As they arrived.</param>
    /// <param name="isStrict">Whether to apply the limits for guests. What the host has is as it is.</param>
    /// <param name="problem">What is wrong with a value, or null.</param>
    /// <exception cref="InvalidDataException">No honest program would send this.</exception>
    public static List<ObjectEdit> Decode(WireObject[] objects, bool isStrict, out string? problem)
    {
        problem = null;
        var edits = new List<ObjectEdit>(objects.Length);
        var seen = new HashSet<StableId>();
        foreach (var item in objects)
        {
            if (item?.Parts == null || item.Id.IsNone || !seen.Add(item.Id) || (item.Created && item.Deleted))
            {
                throw new InvalidDataException("An edit that names an object twice or not at all.");
            }

            var parts = new List<PartEdit>(item.Parts.Count);
            foreach (var (name, part) in item.Parts)
            {
                if (part == null || part.Was is { Length: > 64 } || (item.Deleted && part.Value != null) || (item.Created && part.Was != null))
                {
                    throw new InvalidDataException("A component that makes no sense.");
                }

                object? value = null;
                if (part.Value is { } raw)
                {
                    try
                    {
                        value = Decode(name, raw, isStrict);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        problem ??= exception is LevelEditException ? exception.Message : $"The value for {Shorten(name)} cannot be read.";
                    }
                }

                // Written again: the text of a value must not depend on who wrote it.
                parts.Add(new PartEdit(name, part.Was, value, value == null ? null : TextOf(value)));
            }

            if (parts.Count > Limits.PartsPerObject && isStrict)
            {
                problem ??= "An object has too many components.";
            }

            edits.Add(new ObjectEdit(item.Id, item.Created, item.Deleted, parts));
        }

        return edits;
    }

    /// <summary>What is wrong with an edit that is about to be sent, or null. The host asks the same.</summary>
    public static string? Problem(IReadOnlyList<ObjectEdit> edits)
    {
        try
        {
            foreach (var part in edits.SelectMany(edit => edit.Parts).Where(part => part.Value != null))
            {
                Check(part.Name, part.Value!, part.Text!);
            }

            return edits.Count > Limits.ObjectsPerEdit ? $"One edit cannot change more than {Limits.ObjectsPerEdit} objects in a shared level." : null;
        }
        catch (LevelEditException exception)
        {
            return exception.Message;
        }
    }

    private static object Decode(string name, RawText raw, bool isStrict)
    {
        if (name == Unknown)
        {
            throw new InvalidDataException("This name is only used inside a program.");
        }

        object value;
        if (IsKnown(name, out var type))
        {
            value = LevelJson.Deserialize(raw.Text, type);
            RequireComplete(value);
        }
        else
        {
            // Throws when it is not JSON or too deep, before it gets into the level.
            _ = PropertyMap.Empty.With(name, raw.Text);
            value = raw;
        }

        if (isStrict)
        {
            Check(name, value, raw.Text);
        }

        return value;
    }

    // A value that leaves a field out has null there, whatever its type says.
    private static void RequireComplete(object value)
    {
        var isComplete = value switch
        {
            ObjectName name => name.Value != null,
            SolidShape shape => shape.Solid != null && shape.Solid.Faces.All(face => face is { Material: not null, Mapping: not null }),
            EntityClass entity => entity is { ClassName: not null, Properties: not null },
            MaterialLook look => look is { Material: not null, Color: not null },
            GroupMember member => !member.Group.IsNone,
            OnLayer link => !link.Layer.IsNone,
            Joint joint => !joint.Part.IsNone,
            PrefabLink link => link.Path != null,
            ByHand by => !by.Piece.IsEmpty,
            SharedGrid grid => grid.Name != null,
            SharedValue shared => shared is { Name: not null, Type: not null, Grid: not null, About: not null },
            SharedCells cells => cells is { Value: not null, Cells: not null },
            HeightSurface surface => surface is { Value: not null, Material: not null },
            _ => true
        };
        if (!isComplete)
        {
            throw new JsonException("Something is missing.");
        }
    }

    private static void Check(string name, object value, string text)
    {
        switch (value)
        {
            case RawText:
                Require(name.Length <= Limits.NameLength && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '.' or '-' or '_'),
                    "A component has a name that is not allowed.");
                Require(text.Length <= Limits.TextBytes, $"{name} is too long.");
                break;
            case ObjectName own:
                RequireText(own.Value, "The name");
                Require(own.Value.Length > 0 && own.Value.Trim() == own.Value && own.Value[0] != '@', "The name is not allowed.");
                break;
            case Pose pose:
                RequireNear(pose.Position);
                var q = pose.Rotation;
                Require(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W is > 0.5f and < 2f, "The rotation is not a rotation.");
                break;
            case SolidShape shape:
                Check(shape.Solid);
                break;
            case GearPair gears:
                RequireNear(gears.Other);
                Require(gears is { Teeth: >= 1, OnTeeth: >= 1 }, "A gear has no teeth.");
                break;
            case Cable cable:
                RequireNear(cable.Other);
                Require(float.IsFinite(cable.Radius) && float.IsFinite(cable.OnRadius), "The cable has no size.");
                break;
            case Dimension dimension:
                RequireNear(dimension.Aside);
                Require(Enum.IsDefined(dimension.Kind) && Enum.IsDefined(dimension.Way), "A dimension measures something that does not exist.");
                foreach (var end in (ReadOnlySpan<DimensionEnd>)[dimension.From, dimension.To])
                {
                    RequireNear(end.At);
                    RequireNear(end.Along);
                    Require(Enum.IsDefined(end.Spot), "A dimension holds on to something that does not exist.");
                }

                break;
            case Air air:
                RequireNear(air.Wind);
                Require(air is { Density: > 0 and <= 1000, Gust: >= 0 and <= Air.FastestWind, Every: > 0 and <= 600 }, "The air has numbers that cannot be used.");
                break;
            case Motor motor:
                Require(float.IsFinite(motor.Speed), "The motor has no speed.");
                break;
            case MotorPlace goal:
                Require(float.IsFinite(goal.To), "The motor has no place to go to.");
                break;
            case JointKeys keys:
                Require(keys.Items.Length <= JointKeys.Most && keys.Items.All(key => JointKey.IsFree(key.Key) && Enum.IsDefined(key.Key) && Enum.IsDefined(key.Does) && float.IsFinite(key.Value)), "The joint has keys that do not exist.");
                break;
            case JointLimits limits:
                Require(float.IsFinite(limits.Least) && float.IsFinite(limits.Most), "The joint has no limits.");
                break;
            case JointSpring spring:
                Require(float.IsFinite(spring.Stiffness) && float.IsFinite(spring.Relaxed), "The joint has a spring without numbers.");
                break;
            case EntityClass entity:
                RequireText(entity.ClassName, "The class");
                Require(entity.Properties.Count <= Limits.Properties && text.Length <= Limits.TextBytes, "The entity has too many properties.");
                break;
            case MaterialLook look:
                RequireText(look.Material, "The material");
                Require(MaterialColor.TryParse(look.Color, out _), "The colour is not a colour.");
                break;
            case Repeat repeat:
                Require(repeat.Problem == null, "A repeat has numbers that cannot be shown.");
                RequireNear(repeat.Step);
                RequireNear(new Vector3(0, repeat.Rise, 0));
                break;
            case PrefabLink link:
                Require(link.Path.Length <= LevelFiles.LongestPrefabPath && LevelFiles.IsPrefab(link.Path), "A copy names something that is not a prefab.");
                ProjectPaths.Split(link.Path);
                Require(LevelPrefabs.IsUsable(link.Factor), "A copy has a size that cannot be shown.");
                break;
            case Grown grown:
                Require(grown.Script.Length <= LevelFiles.LongestPrefabPath && (ScriptFiles.IsScript(grown.Script) || OldFlowFiles.IsFlow(grown.Script)), "A living object names something that is not a script.");
                ProjectPaths.Split(grown.Script);
                Require(grown.Settings.Count <= Limits.Properties && text.Length <= Limits.TextBytes, "A living object has too many settings.");
                break;
            case GrownFrom from:
                Require(from.Points.Length is > 0 and <= Limits.Corners && from.Height is >= 0 and <= Limits.Farthest, "What a living object grows from is empty or too large.");
                foreach (var point in from.Points)
                {
                    RequireNear(point);
                }

                break;
            case GrownOn on:
                Require(on.Things.Length <= Limits.Corners && !on.Things.Any(id => id.IsNone), "Something grows on too many things.");
                break;
            case GrownOnGone gone:
                Require(gone.Things.Length <= Limits.Corners && gone.Things.Sum(thing => thing.Places.Length) <= GrownOnGone.MostPlaces, "Too much is kept of what something grew on.");
                foreach (var thing in gone.Things)
                {
                    Require(thing.Name.Length <= Limits.TextBytes, "A name is too long.");
                    foreach (var place in thing.Places)
                    {
                        RequireNear(place.Point);
                        RequireNear(place.Along);
                        RequireNear(place.Answer?.Position ?? Vector3.Zero);
                        RequireNear(place.Answer?.Direction ?? Vector3.Zero);
                    }
                }

                break;
            case ByHand by:
                Require(by.Piece.Path.Length <= PieceName.Longest && !by.Piece.Path.Any(char.IsControl), "The name of a piece is too long or has characters that are not allowed.");
                break;
            case SharedGrid grid:
                RequireText(grid.Name, "The name of a grid");
                RequireNear(grid.At);
                Require(grid is { East: > 0, Up: > 0, South: > 0, Cell: >= 0.001f and <= 1000 } && (long)grid.East * grid.Up is <= Limits.Cells and var layer && layer * grid.South <= Limits.Cells,
                    "A grid has no cells or too many.");
                break;
            case SharedValue shared:
                RequireText(shared.Name, "The name of a value");
                RequireText(shared.Grid, "The name of a grid");
                Require(ScriptTypes.Find(shared.Type) is { CanBeTyped: true }, "A value of the level has a type that does not exist.");
                Require(text.Length <= Limits.TextBytes, "What is said about a value is too long.");
                break;
            case SharedCells cells:
                RequireText(cells.Value, "The name of a value");
                Require(cells.Tile >= 0 && cells.Cells.Length <= Limits.CellsText, "Cells are nowhere, or too much is in them.");
                break;
            case HeightSurface surface:
                RequireText(surface.Value, "The name of a value");
                RequireText(surface.Material, "The material");
                break;
            case PieceMaterial material:
                RequireText(material.Material, "The material");
                break;
        }
    }

    private static void Check(Solid solid)
    {
        Require(solid.Vertices.Length is > 0 and <= Limits.Vertices && solid.Faces.Length is > 0 and <= Limits.Vertices
                && solid.NextVertexId <= Limits.ElementId && solid.NextFaceId <= Limits.ElementId, "The shape is empty or too complicated.");
        foreach (var vertex in solid.Vertices)
        {
            RequireNear(vertex.Position);
        }

        var work = 0L;
        foreach (var face in solid.Faces)
        {
            Require(face.Vertices.Length <= Limits.Corners, "A face has too many corners.");
            work += (long)face.Vertices.Length * face.Vertices.Length * face.Vertices.Length;
            RequireText(face.Material, "A material");
            var mapping = face.Mapping;
            Require(IsSmall(mapping.Scale.X) && IsSmall(mapping.Scale.Y) && IsSmall(mapping.Offset.X) && IsSmall(mapping.Offset.Y)
                    && float.IsFinite(mapping.Rotation), "A texture is placed too far away.");
        }

        Require(work <= Limits.Work, "The shape is too complicated.");
    }

    private static void RequireNear(Vector3 point)
    {
        Require(IsSmall(point.X) && IsSmall(point.Y) && IsSmall(point.Z), "A place is too far away.");
    }

    private static bool IsSmall(float number)
    {
        return Math.Abs(number) <= Limits.Farthest; // False for NaN.
    }

    private static void RequireText(string text, string what)
    {
        Require(text.Length <= Limits.NameLength && !text.Any(char.IsControl), $"{what} is too long or has characters that are not allowed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new LevelEditException("not_allowed", message);
        }
    }

    private static string Shorten(string name)
    {
        return name.Length <= 40 ? name : name[..40] + "…";
    }
}
