//
// ILevelEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Layer.Levels;

/// <summary>
///     Changes documents: runs operations, groups them into transactions, undoes and redoes them.
/// </summary>
/// <remarks>
///     <para>
///         <b>One call, one undo step.</b> Everything between <see cref="Begin" /> and <see cref="Commit" /> is one
///         step instead. Each session has its own history, and undo only takes back what that user did.
///     </para>
///     <para>
///         <b>When others changed the same thing.</b> Undo sets a value back only if it is still what the step
///         left behind. Where another user has changed it since, their value stays and the result has a warning
///         that says what was left alone and who changed it.
///     </para>
///     <para>
///         <b>In a shared level</b> an edit is also refused when the user may only look, or when somebody else holds one of
///         the objects. What was done goes into <see cref="LevelSharing.Outbox" />.
///     </para>
///     <para>
///         <b>Stateless.</b> Documents and sessions hold all the state, so a different implementation can take over
///         in the middle of a transaction. Implementations must keep it that way, and must ask the container for
///         <see cref="ILevelOperation" />s on every call, because operations can be added and replaced at run time.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelEditor : IModule
{
    /// <summary>The operations that are available now, sorted by name.</summary>
    IReadOnlyList<OperationInfo> GetOperations();

    /// <summary>
    ///     The objects that names or ids mean, looked up the way operations do it: names first, then ids, and
    ///     <c>@selection</c> for what this user has selected.
    /// </summary>
    /// <exception cref="LevelEditException">There is no such object, or several have the name.</exception>
    IReadOnlyList<Entity> Find(LevelSession session, params IReadOnlyList<string> references);

    /// <summary>
    ///     Runs the operation that takes this request. For the typed requests of
    ///     <c>Fluint.Layer.Levels.Operations</c>; everything else goes through <see cref="ExecuteJson" />.
    /// </summary>
    /// <param name="session">On whose behalf.</param>
    /// <param name="request">For example a <see cref="TranslateRequest" />.</param>
    /// <exception cref="LevelEditException">It cannot be done. Nothing was changed.</exception>
    EditResult Execute(LevelSession session, object request);

    /// <summary>
    ///     Runs operations written as JSON: one object such as
    ///     <c>{"op": "create_box", "min": [0,0,0], "max": [2,1,2]}</c>, or a list of them. A list is one undo step;
    ///     if one of its operations fails, none of them happened. Later ones can refer to objects that earlier ones
    ///     created by the names they were given.
    /// </summary>
    /// <param name="session">On whose behalf.</param>
    /// <param name="json">The operations.</param>
    /// <param name="label">What to call the undo step. Left out: the operation's name, or <c>batch</c> for a list.</param>
    /// <returns>
    ///     Always a result: a mistake in the JSON or a request that cannot be done gives <c>ok: false</c> and an
    ///     error that says what would be valid.
    /// </returns>
    EditResult ExecuteJson(LevelSession session, string json, string? label = null);

    /// <summary>
    ///     Like <see cref="ExecuteJson" />, but in place of the user's newest step: that one is taken back first, and both
    ///     together are one undo step. New objects get the ids and names of the ones they replace, as far as there are
    ///     matching ones. This is how something that was just built can still be adjusted without a transaction that stays
    ///     open while the person thinks.
    /// </summary>
    /// <returns>
    ///     Always a result. When it cannot be done, also because somebody else has changed something the step did, nothing
    ///     is changed and the step stays as it was.
    /// </returns>
    EditResult Amend(LevelSession session, string json);

    /// <summary>
    ///     Runs code as if it were an operation. For parts of the program that edit directly, such as a mouse drag;
    ///     something others should be able to ask for belongs in an <see cref="ILevelOperation" />.
    /// </summary>
    EditResult Edit(LevelSession session, string label, Action<IEditContext> edit);

    /// <summary>
    ///     Opens a transaction. The edits that follow are visible at once, but become one undo step on
    ///     <see cref="Commit" /> or disappear on <see cref="Rollback" />.
    /// </summary>
    /// <param name="session">On whose behalf.</param>
    /// <param name="label">What to call the undo step.</param>
    /// <param name="held">
    ///     What is about to be dragged. In a shared level nobody else can change these objects until the transaction
    ///     is closed; elsewhere it means nothing. See <see cref="LevelHold" />.
    /// </param>
    /// <exception cref="LevelEditException">
    ///     The session already has one open, or in a shared level somebody else holds one of the objects.
    /// </exception>
    void Begin(LevelSession session, string label, IReadOnlyList<StableId>? held = null);

    /// <summary>Closes the transaction and keeps what was done. The result lists the net effect.</summary>
    EditResult Commit(LevelSession session);

    /// <summary>Takes back everything since <see cref="Begin" />.</summary>
    /// <param name="session">Whose transaction.</param>
    /// <param name="keepOpen">
    ///     True starts the transaction over instead of closing it. A mouse drag calls this before every new
    ///     position, so that it always calculates from the original state.
    /// </param>
    EditResult Rollback(LevelSession session, bool keepOpen = false);

    /// <summary>Takes back the user's newest step.</summary>
    /// <exception cref="LevelEditException">There is nothing to undo, or a transaction is open.</exception>
    EditResult Undo(LevelSession session);

    /// <summary>
    ///     Takes back one particular step, also when it is not the newest. What later steps, of this user or of others, have
    ///     changed since stays, and the result has a warning for it.
    /// </summary>
    /// <exception cref="LevelEditException">The step is not in the user's undo list any more, or a transaction is open.</exception>
    EditResult Undo(LevelSession session, LevelUndoStep step);

    /// <summary>Does the step again that was undone last. New edits empty the redo list.</summary>
    /// <exception cref="LevelEditException">There is nothing to redo, or a transaction is open.</exception>
    EditResult Redo(LevelSession session);
}

/// <summary>An operation as a caller sees it.</summary>
public sealed record OperationInfo(string Name, string Description, IReadOnlyList<OperationParameter> Parameters);

/// <summary>One parameter of an operation.</summary>
/// <param name="Name">The JSON name.</param>
/// <param name="Type">
///     The JSON form: <c>text</c>, <c>number</c>, <c>integer</c>, <c>boolean</c>, <c>vector2</c>, <c>vector3</c>,
///     <c>faces</c>, <c>edge</c>, <c>properties</c>, <c>choice</c>, or one of these followed by <c>[]</c>.
/// </param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="Description">What it means.</param>
/// <param name="Choices">The allowed words of a <c>choice</c>.</param>
public sealed record OperationParameter(string Name, string Type, bool Required, string Description,
    IReadOnlyList<string>? Choices)
{
    /// <summary>The value it has when it is left out, as JSON; null when there is none to name.</summary>
    public string? Default
    {
        get;
        init;
    }

    /// <summary>The limits, when it says of how many pieces a shape is made. See <see cref="CountAttribute" />.</summary>
    public (int Least, int Most)? Count
    {
        get;
        init;
    }
}
