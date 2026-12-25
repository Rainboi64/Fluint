//
// EditContext.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Measuring;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Editor;

/// <summary>What an operation sees. Lives for one edit.</summary>
/// <param name="session">On whose behalf.</param>
/// <param name="operations">The operations there are, for those that use others.</param>
/// <param name="replaced">
///     The step that this edit takes the place of. New objects get the names and ids of the ones it had created, so that
///     whoever refers to them still finds them.
/// </param>
/// <param name="dimensions">Says what becomes of the dimensions on what is deleted. Null when no loaded module does.</param>
internal sealed class EditContext(LevelSession session, Func<IReadOnlyList<ILevelOperation>> operations,
    IEnumerable<Change>? replaced = null, IDimensions? dimensions = null) : IEditContext
{
    private const string CreatedWord = "@created";
    private const string SelectionWord = "@selection";
    private const int LongestName = 100;
    private const int DeepestNesting = 8;

    private readonly List<Entity> _created = [];
    private readonly List<(StableId Id, string Name)> _former = FormerObjects(replaced ?? []);
    private readonly List<string> _warnings = [];
    private bool _hasCreated;
    private HashSet<string>? _names;
    private int _depth;

    public IReadOnlyList<string> Warnings => _warnings;

    private Registry Registry => Document.Registry;

    public LevelDocument Document => Session.Document;

    public LevelSession Session
    {
        get;
    } = session;

    public Entity Find(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new LevelEditException("unknown_object", "The name of the object is empty.", KnownNames(""));
        }

        if (reference is SelectionWord or CreatedWord)
        {
            var several = FindAll([reference]);
            return several.Count == 1
                ? several[0]
                : throw new LevelEditException("ambiguous_object",
                    $"This needs a single object, but {several.Count} are {(reference == SelectionWord ? "selected" : "new")}.", "Name one of them.");
        }

        var named = Document.FindByName(reference);
        return named.Count switch
        {
            1 => named[0],
            // Names first: "bed-1" is a sensible name and also a valid way to write an id.
            0 when StableId.TryParse(reference, out var id) && Registry.TryGetEntity(id, out var byId) => byId,
            0 when CopyAround(reference) is { } copy => throw LevelPrefabs.RefuseInside(Document, copy, reference),
            0 => throw new LevelEditException("unknown_object", $"There is no object with the name or id \"{reference}\".",
                KnownNames(reference)),
            _ => throw new LevelEditException("ambiguous_object",
                $"{named.Count} objects are called \"{reference}\".",
                $"Use an id: {string.Join(", ", named.Select(Document.IdOf))}.")
        };
    }

    public IReadOnlyList<Entity> FindAll(IReadOnlyList<string> references)
    {
        var found = new List<Entity>();
        foreach (var reference in references)
        {
            if (reference == SelectionWord)
            {
                found.AddRange(Session.SelectedObjects());
                if (found.Count == 0)
                {
                    throw new LevelEditException("nothing_selected", "Nothing is selected.",
                        "Select something first, or name the objects.");
                }
            }
            else if (reference == CreatedWord)
            {
                found.AddRange(_created.Where(Registry.IsAlive));
                if (found.Count == 0)
                {
                    throw new LevelEditException("nothing_created", "The steps before this one have made nothing.",
                        "\"@created\" is for a list of steps, after one that makes an object. Or name the objects.");
                }
            }
            else
            {
                found.Add(Find(reference));
            }
        }

        return found.Count > 0
            ? found.Distinct().ToList()
            : throw new LevelEditException("unknown_object", "The list of objects is empty.", KnownNames(""));
    }

    public IReadOnlyList<Entity> FindMembers(IReadOnlyList<string> references)
    {
        var members = new List<Entity>();
        foreach (var entity in FindAll(references))
        {
            AddMembers(entity, members);
        }

        // A changed piece without a place of its own goes where its living object goes, or the changed piece that it is on.
        var all = members.ToHashSet();
        var carried = all.Where(Registry.Has<ByHand>).SelectMany(Document.Growths.ChangesOn).ToHashSet();
        members.RemoveAll(entity => Registry.Has<ByHand>(entity) && !Registry.Has<Pose>(entity) && Document.GroupOf(entity) is { } thing
                                      && (all.Contains(thing) || carried.Contains(entity)));
        return members.Count > 0
            ? members.Distinct().ToList()
            : throw new LevelEditException("empty_group", $"There is nothing in {string.Join(", ", references)}.");
    }

    public IReadOnlyList<Entity> FindSolids(IReadOnlyList<string> references)
    {
        var members = FindMembers(references);
        var solids = members.Where(entity => Document.KindOf(entity) == LevelObjectKind.Solid).ToList();
        if (members.Where(IsWhole).ToList() is { Count: > 0 } copies)
        {
            // One that was named is meant. One that happens to be in a group is not a reason to refuse the rest.
            var named = FindAll(references);
            if (solids.Count == 0 || copies.Exists(named.Contains))
            {
                throw LevelPrefabs.RefuseInside(Document, copies.Find(named.Contains) is { IsNull: false } first ? first : copies[0]);
            }

            Warn($"{string.Join(", ", copies.Take(5).Select(Document.NameOf))}{(copies.Count > 5 ? $" and {copies.Count - 5} more" : "")} stayed as they are, because they are copies of prefabs or have grown.");
        }

        return solids.Count > 0
            ? solids
            : throw new LevelEditException("not_a_solid",
                $"There is no solid in {string.Join(", ", references)}.", "This works on blocks only.");
    }

    public IReadOnlyList<int> FindFaces(Entity solid, FaceSelector faces)
    {
        if (IsWhole(solid))
        {
            throw LevelPrefabs.RefuseInside(Document, solid);
        }

        if (!Document.TryGetSolid(solid, out var shape))
        {
            throw new LevelEditException("not_a_solid", $"{Document.NameOf(solid)} is not a solid.");
        }

        var pose = Document.PoseOf(solid);
        var bySide = shape.Faces.ToLookup(
            face => LevelAxes.Nearest(pose.DirectionToWorld(shape.Normal(face)).ToVector3()), face => face.Id);
        var found = new SortedSet<int>();
        foreach (var item in faces.Items)
        {
            if (int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                if (!shape.TryGetFace(id, out _))
                {
                    throw NoSuchFace(solid, shape, pose, item);
                }

                found.Add(id);
                continue;
            }

            var word = item.ToLowerInvariant();
            if (word == "all")
            {
                found.UnionWith(shape.Faces.Select(face => face.Id));
                continue;
            }

            word = word switch { "top" => "up", "bottom" => "down", _ => word };
            if (word.Length == 0 || !char.IsLetter(word[0]) || !Enum.TryParse<LevelDirection>(word, true, out var side)
                || !bySide.Contains(side))
            {
                throw NoSuchFace(solid, shape, pose, item);
            }

            found.UnionWith(bySide[side]);
        }

        return found.Count > 0 ? found.ToList() : throw NoSuchFace(solid, shape, pose, "");
    }

    public Vector3 Snap(Vector3 point)
    {
        if (!Session.Grid.Snap || _depth > 0)
        {
            return point;
        }

        var snapped = Session.Grid.SnapPoint(point);
        if ((snapped - point).Length() > 1e-5f)
        {
            Warn(string.Create(CultureInfo.InvariantCulture,
                $"[{point.X}, {point.Y}, {point.Z}] was moved to [{snapped.X}, {snapped.Y}, {snapped.Z}] on the {Session.Grid.Size} m grid."));
        }

        return snapped;
    }

    public Entity Create(string? name, string defaultName)
    {
        name = name == null ? FormerName(defaultName) ?? Numbered(defaultName) : CheckedName(name);
        var entity = FormerId(name) is { IsNone: false } id ? Registry.Create(id) : Registry.Create();
        _created.Add(entity);
        SetName(entity, name);
        if (Registry.TryGetEntity(Session.ActiveLayer, out _))
        {
            Registry.Set(entity, new OnLayer(Session.ActiveLayer));
        }

        return entity;
    }

    public Entity CreateSetting()
    {
        return Registry.Create();
    }

    public Entity CreateSolid(string? name, string defaultName, Solid worldShape)
    {
        ArgumentNullException.ThrowIfNull(worldShape);
        if (worldShape.Bounds() is not { } bounds)
        {
            throw new LevelEditException("empty_shape", "The shape has no faces.");
        }

        var entity = Create(name, defaultName);
        var pose = Pose.At(bounds.Center);
        Registry.Set(entity, pose);
        Registry.Set(entity, new SolidShape(
            worldShape.WithPositions(vertex => pose.ToLocal(vertex.Position).ToVector3())));
        return entity;
    }

    public void Rename(Entity entity, string name)
    {
        var old = Document.NameOf(entity);
        if (old == name)
        {
            return;
        }

        SetName(entity, CheckedName(name));
        if (!Registry.Has<GroupMarker>(entity) && !Registry.Has<Grown>(entity))
        {
            return;
        }

        foreach (var member in Document.AllMembersOf(entity))
        {
            if (LevelNames.InStep(Document.NameOf(member), old, name) is not { } wanted)
            {
                continue;
            }

            var free = FreeName(wanted);
            if (free != wanted)
            {
                Warn($"{Document.NameOf(member)} is now called {free}, because {wanted} was taken.");
            }

            SetName(member, CheckedName(free));
        }
    }

    public string FreeName(string wanted)
    {
        if (!Names().Contains(wanted))
        {
            return wanted;
        }

        // box-3 becomes box-4, not box-3-1.
        var dash = wanted.LastIndexOf('-');
        var hasNumber = dash > 0 && int.TryParse(wanted.AsSpan(dash + 1), NumberStyles.None, null, out _);
        return Numbered(hasNumber ? wanted[..dash] : wanted);
    }

    public void Set<T>(Entity entity, T component) where T : struct
    {
        // Other types would tie the open document to the module that defines them, or not be saved.
        if (typeof(T).Assembly != typeof(LevelDocument).Assembly || !ComponentTypes.TryGetName(typeof(T), out _))
        {
            throw new ArgumentException(
                $"{typeof(T)} cannot be stored in a level. Use the components of Fluint.Layer.Levels; " +
                "put data of your own into EntityClass.Properties.", nameof(component));
        }

        Registry.Set(entity, component);
        _names = typeof(T) == typeof(ObjectName) ? null : _names;
    }

    public bool Remove<T>(Entity entity) where T : struct
    {
        return Registry.Remove<T>(entity);
    }

    public Entity Copy(Entity entity, string name)
    {
        var copy = Registry.Create();
        _created.Add(copy);
        var id = Document.IdOf(copy);
        foreach (var component in Registry.GetComponents(entity))
        {
            Registry.Apply(Change.ComponentAdded(id, component.TypeName, component.Value));
        }

        SetName(copy, CheckedName(name));
        return copy;
    }

    public void Delete(Entity entity)
    {
        LeaveDimensions([entity, .. Document.AllMembersOf(entity)]);
        if (Registry.Has<GroupMarker>(entity) || Registry.Has<Grown>(entity) || HasJoints())
        {
            foreach (var member in Document.AllMembersOf(entity))
            {
                Registry.Destroy(member);
            }
        }

        Registry.Destroy(entity);
        _names = null;
    }

    public void LetGoOf(Entity entity)
    {
        LeaveDimensions([entity]);
    }

    // What was measured on it stays where it is, and says that something is gone.
    private void LeaveDimensions(IReadOnlyCollection<Entity> gone)
    {
        var isAny = false;
        foreach (var _ in Registry.View<Dimension>())
        {
            isAny = true;
            break;
        }

        if (!isAny || dimensions == null)
        {
            return;
        }

        foreach (var (left, dimension) in dimensions.LeaveBehind(Document, gone))
        {
            Set(left, dimension);
        }
    }

    public void Do(string operation, object parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(parameters);
        if (_depth >= DeepestNesting)
        {
            throw new InvalidOperationException($"{operation} uses operations that use operations, {DeepestNesting} deep. Is it using itself?");
        }

        var step = JsonSerializer.SerializeToNode(parameters, parameters.GetType(), LevelJson.OptionsFor(parameters.GetType()))!.AsObject();
        step["op"] = operation;
        using var json = JsonDocument.Parse(step.ToJsonString());
        var (found, request) = OperationCatalogue.Read(operations(), json.RootElement);
        _depth++;
        try
        {
            found.Execute(request, this);
        }
        finally
        {
            _depth--;
        }
    }

    public void Warn(string message)
    {
        if (!_warnings.Contains(message))
        {
            _warnings.Add(message);
        }
    }

    private static List<(StableId, string)> FormerObjects(IEnumerable<Change> replaced)
    {
        var changes = replaced.ToList();
        var names = changes.Where(change => change.NewValue is ObjectName).ToDictionary(change => change.EntityId, change => ((ObjectName)change.NewValue!).Value);
        return changes.Where(change => change.Kind == ChangeKind.EntityCreated)
            .Select(change => (change.EntityId, names.GetValueOrDefault(change.EntityId, ""))).ToList();
    }

    // box-2 stays box-2, even when box-1 has become free.
    private string? FormerName(string prefix)
    {
        return _former.Select(former => former.Name).FirstOrDefault(name => name.StartsWith($"{prefix}-", StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length + 1), NumberStyles.None, null, out _) && !Names().Contains(name));
    }

    // The object of the same name, such as room-1.floor. When a box becomes stairs there is none; then the first new
    // object follows the first old one.
    private StableId FormerId(string name)
    {
        var index = _former.FindIndex(former => former.Name == name);
        index = index < 0 && !_hasCreated && _former.Count > 0 ? 0 : index;
        _hasCreated = true;
        if (index < 0)
        {
            return StableId.None;
        }

        var id = _former[index].Id;
        _former.RemoveAt(index);
        return id;
    }

    private void AddMembers(Entity entity, List<Entity> members)
    {
        switch (Document.KindOf(entity))
        {
            case LevelObjectKind.Repeat:
                members.Add(entity);
                goto case LevelObjectKind.Group;
            case LevelObjectKind.Group:
                members.AddRange(Document.AllMembersOf(entity)
                    .Where(member => Document.KindOf(member) != LevelObjectKind.Group));
                break;
            case LevelObjectKind.Layer:
                foreach (var member in Document.Objects().Where(member => Document.LayerOf(member) == entity))
                {
                    if (Document.KindOf(member) != LevelObjectKind.Layer)
                    {
                        AddMembers(member, members);
                    }
                }

                break;
            case LevelObjectKind.Living:
                members.Add(entity);
                members.AddRange(Document.MembersOf(entity));
                break;
            default:
                members.Add(entity);
                members.AddRange(JointsIn(entity));
                break;
        }
    }

    // A joint goes where its part goes.
    private IEnumerable<Entity> JointsIn(Entity entity)
    {
        return HasJoints() ? Document.MembersOf(entity).Where(Registry.Has<Joint>) : [];
    }

    // Looking for members means looking at every object, which most levels need not pay for.
    private bool HasJoints()
    {
        foreach (var _ in Registry.View<Joint>())
        {
            return true;
        }

        return false;
    }

    /// <summary>Whether its parts are no objects of the level, because it is a copy of a prefab or alive.</summary>
    private bool IsWhole(Entity entity)
    {
        return Registry.Has<PrefabLink>(entity) || Registry.Has<Grown>(entity) || Registry.Has<ByHand>(entity);
    }

    /// <summary>The copy that "door-1/leaf" is about. Null when there is none, so the name is only wrong.</summary>
    private Entity? CopyAround(string reference)
    {
        for (var slash = reference.LastIndexOf('/'); slash > 0; slash = reference.LastIndexOf('/', slash - 1))
        {
            if (Document.FindByName(reference[..slash]).FirstOrDefault(entity => IsWhole(entity) || Registry.Has<Repeat>(entity)) is { IsNull: false } copy)
            {
                return copy;
            }
        }

        return null;
    }

    private LevelEditException NoSuchFace(Entity entity, Solid shape, Pose pose, string item)
    {
        var name = Document.NameOf(entity);
        var known = shape.Faces.Take(40).Select(face =>
            $"{face.Id} ({LevelAxes.Nearest(pose.DirectionToWorld(shape.Normal(face)).ToVector3()).ToString().ToLowerInvariant()})");
        return new LevelEditException("unknown_face",
            item.Length == 0 ? "No faces were given." : $"{name} has no face \"{item}\".",
            $"Its faces are {string.Join(", ", known)}{(shape.Faces.Length > 40 ? " …" : "")}. \"all\" means every face.");
    }

    private HashSet<string> Names()
    {
        return _names ??= [.. Document.Objects().Select(Document.NameOf)];
    }

    private void SetName(Entity entity, string name)
    {
        Registry.Set(entity, new ObjectName(name));
        _names?.Add(name);
    }

    private string Numbered(string prefix)
    {
        var names = Names();
        for (var number = 1;; number++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"{prefix}-{number}");
            if (!names.Contains(name))
            {
                return name;
            }
        }
    }

    private string CheckedName(string name)
    {
        const string rule = "Use 1 to 100 letters, digits, spaces or signs, not starting with @, for example \"wall-3\".";
        if (string.IsNullOrWhiteSpace(name) || name.Length > LongestName || name.Trim() != name || name[0] == '@'
            || name.Any(char.IsControl))
        {
            throw new LevelEditException("invalid_name", $"\"{name}\" cannot be a name.", rule);
        }

        if (StableId.TryParse(name, out var id) && Registry.TryGetEntity(id, out _))
        {
            throw new LevelEditException("invalid_name", $"\"{name}\" cannot be a name, because it is an object's id.", rule);
        }

        if (Names().Contains(name))
        {
            throw new LevelEditException("name_taken", $"There is already an object called \"{name}\".",
                $"\"{FreeName(name)}\" is free.");
        }

        return name;
    }

    private string KnownNames(string wanted)
    {
        var names = Document.Objects().Select(Document.NameOf).Distinct().ToList();
        if (names.Count == 0)
        {
            return "The level is empty.";
        }

        var close = names.Select(name => (Name: name, Distance: Distance(name, wanted)))
            .Where(pair => wanted.Length > 0 && (pair.Distance <= Math.Max(1, wanted.Length / 3)
                                                 || pair.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(pair => pair.Distance).ThenBy(pair => pair.Name, StringComparer.Ordinal).Take(5)
            .Select(pair => pair.Name).ToImmutableArray();
        return close.Length > 0
            ? $"Did you mean {string.Join(" or ", close)}?"
            : $"Objects: {string.Join(", ", names.Take(20))}{(names.Count > 20 ? $" and {names.Count - 20} more" : "")}.";
    }

    /// <summary>How many letters have to be typed differently to get from one word to the other (Levenshtein).</summary>
    internal static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var same = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]);
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (same ? 0 : 1)));
            }
        }

        return row[b.Length];
    }
}
