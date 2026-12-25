//
// IEditContext.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Operations;

/// <summary>
///     What an operation works with: the document, the user who asked, and the only means of changing anything.
///     Valid until the operation returns.
/// </summary>
public interface IEditContext
{
    LevelDocument Document
    {
        get;
    }

    LevelSession Session
    {
        get;
    }

    /// <summary>
    ///     Finds an object by name or id.
    /// </summary>
    /// <exception cref="LevelEditException">There is none, or several share the name. Names the closest matches.</exception>
    Entity Find(string reference);

    /// <summary>
    ///     Finds several objects. The word <c>@selection</c> stands for everything the user has selected, and
    ///     <c>@created</c> for what this edit has made so far, which is how a step of a list goes on with what the steps before
    ///     it have built. Each object is listed once.
    /// </summary>
    /// <exception cref="LevelEditException">The list is empty or something in it does not exist.</exception>
    IReadOnlyList<Entity> FindAll(IReadOnlyList<string> references);

    /// <summary>
    ///     Like <see cref="FindAll" />, but a group or layer stands for everything in it and is itself left out.
    /// </summary>
    IReadOnlyList<Entity> FindMembers(IReadOnlyList<string> references);

    /// <summary>Like <see cref="FindMembers" />, but only solids.</summary>
    /// <exception cref="LevelEditException">None of them is a solid.</exception>
    IReadOnlyList<Entity> FindSolids(IReadOnlyList<string> references);

    /// <summary>The ids of the faces meant. See <see cref="FaceSelector" />.</summary>
    /// <exception cref="LevelEditException">The solid has no such face. Lists the ones it has.</exception>
    IReadOnlyList<int> FindFaces(Entity solid, FaceSelector faces);

    /// <summary>The point moved to the user's grid, or unchanged when the user has snapping off.</summary>
    Vector3 Snap(Vector3 point);

    /// <summary>
    ///     Creates an empty object on the user's active layer. Add components with <see cref="Set{T}" />.
    /// </summary>
    /// <param name="name">The name the caller asked for, or null.</param>
    /// <param name="defaultName">Used with a number when <paramref name="name" /> is null: <c>box</c> gives <c>box-1</c>.</param>
    /// <exception cref="LevelEditException">The name is taken or not allowed.</exception>
    Entity Create(string? name, string defaultName);

    /// <summary>
    ///     Creates an entity that is not an object in the level but something to remember with it, such as a
    ///     <see cref="MaterialLook" />. It has no name and is on no layer.
    /// </summary>
    Entity CreateSetting();

    /// <summary>
    ///     Creates a solid from a shape given in world space. Its origin is put in the middle of its bounds.
    /// </summary>
    Entity CreateSolid(string? name, string defaultName, Solid worldShape);

    /// <summary>
    ///     Gives a new or existing object a name, after checking that it is free. When a group gets another name, the
    ///     members whose names start with the old one follow: <c>hall.north</c> becomes <c>lobby.north</c>.
    /// </summary>
    void Rename(Entity entity, string name);

    /// <summary>A name that is free: <paramref name="wanted" /> itself or with a number behind it.</summary>
    string FreeName(string wanted);

    /// <summary>
    ///     Adds or replaces a component. The type must be one of those in <c>Fluint.Layer.Levels</c>.
    /// </summary>
    void Set<T>(Entity entity, T component) where T : struct;

    bool Remove<T>(Entity entity) where T : struct;

    /// <summary>Copies an object with all its components under a new id. The name is not copied; give it one.</summary>
    Entity Copy(Entity entity, string name);

    /// <summary>Dimensions that hold on to an object let go of it and stay where they are. For something that goes on as another kind of object; <see cref="Delete" /> does it by itself.</summary>
    void LetGoOf(Entity entity);

    /// <summary>Deletes an object. Deleting a group deletes what is in it.</summary>
    void Delete(Entity entity);

    /// <summary>
    ///     Runs another operation as a part of this one, which is how a door cuts its hole with <c>subtract</c>. It is
    ///     named and given parameters like in JSON, so it can come from any module. The coordinates are taken as they
    ///     are: this operation has put its own on the user's grid already.
    /// </summary>
    /// <param name="operation">For example <c>create_box</c>.</param>
    /// <param name="parameters">
    ///     An object with a property per parameter, for example <c>new { Min = low, Max = high, Material = "wood" }</c>.
    ///     Those that are null are left out.
    /// </param>
    /// <exception cref="LevelEditException">It does not exist or cannot be done. The whole edit is taken back.</exception>
    void Do(string operation, object parameters);

    /// <summary>Tells the caller about something that worked but may not be what they expected.</summary>
    void Warn(string message);
}
