//
// IApprovalRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Approvals;

/// <summary>
///     Asks the person at the window whether something may happen, and carries it out only after they said yes.
/// </summary>
/// <remarks>
///     <para>
///         For actions a program asks for and only a person may decide on, such as running code that an agent wrote.
///         Nobody waits: <see cref="Ask" /> returns at once, and whoever asked looks at <see cref="Find" /> later.
///     </para>
///     <para>
///         A yes is good for one run of the one action that was asked about. Nothing is remembered for the next time.
///     </para>
///     <para>
///         <see cref="Allow" />, <see cref="Refuse" /> and <see cref="Undo" /> are for the window that shows the question.
///         They do nothing when a command is running or when an agent is moving the mouse with scripted input, so there
///         is no command with which an agent can answer its own question.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IApprovalRequests : IModule
{
    /// <summary>Whether a window is open that shows questions. Without one, every question is refused at once.</summary>
    bool CanAsk
    {
        get;
    }

    /// <summary>Whether an answer given at this moment comes from the person.</summary>
    bool CanAnswer
    {
        get;
    }

    /// <summary>The latest questions, answered ones too, oldest first.</summary>
    IReadOnlyList<ApprovalRequest> Requests
    {
        get;
    }

    /// <summary>
    ///     Puts a question to the person. An unanswered question of the same kind about the same subject is withdrawn, so
    ///     the person only sees the newest.
    /// </summary>
    /// <param name="question">What the person reads.</param>
    /// <param name="run">
    ///     The action. Called at most once, on a background thread, after the person allowed it. Time has passed since the
    ///     question was asked, so it has to check that it still does exactly what the question said.
    /// </param>
    ApprovalRequest Ask(ApprovalQuestion question, Func<ApprovalOutcome> run);

    ApprovalRequest? Find(int id);

    /// <summary>For the window: it shows the questions from now on, until the result is disposed.</summary>
    IDisposable ShowQuestions();

    /// <summary>For the window: the person allows it. False when the question is not open any more or it was not the person.</summary>
    bool Allow(int id);

    /// <summary>For the window: the person says no, and may say why.</summary>
    bool Refuse(int id, string? reason = null);

    /// <summary>For the window: the person takes back what they allowed.</summary>
    bool Undo(int id);
}

/// <summary>What the person reads before they decide.</summary>
public sealed record ApprovalQuestion
{
    /// <summary>What sort of action it is, for programs: <c>module</c>.</summary>
    public required string Kind
    {
        get;
        init;
    }

    /// <summary>What it is about, for example the name of a module.</summary>
    public required string Subject
    {
        get;
        init;
    }

    /// <summary>What the one who asks calls itself. It can claim any name.</summary>
    public required string AskedBy
    {
        get;
        init;
    }

    /// <summary>What Fluint itself knows about the action, in one line: "New, version 1".</summary>
    public required string Facts
    {
        get;
        init;
    }

    /// <summary>What the one who asks says about it. Shown as their words, because nobody checked them.</summary>
    public string Words
    {
        get;
        init;
    } = "";

    /// <summary>What can go wrong if the person says yes.</summary>
    public required string Warning
    {
        get;
        init;
    }

    /// <summary>The files that are different, for an action that is about files.</summary>
    public IReadOnlyList<ApprovalChange> Changes
    {
        get;
        init;
    } = [];
}

/// <summary>One file that is new, different or gone.</summary>
/// <param name="Path">Relative to the subject's folder.</param>
/// <param name="Lines">The changed lines and a few around them, or a note when the file is not text.</param>
/// <param name="Added">How many lines are new.</param>
/// <param name="Removed">How many lines are gone.</param>
public sealed record ApprovalChange(string Path, IReadOnlyList<ApprovalLine> Lines, int Added, int Removed);

public enum ApprovalMark
{
    Same,
    Added,
    Removed,

    /// <summary>Not a line of the file but a remark about it, such as "20 lines that did not change".</summary>
    Note
}

public readonly record struct ApprovalLine(ApprovalMark Mark, string Text);

/// <summary>How the action went.</summary>
/// <param name="Ok">Whether it did what was asked for.</param>
/// <param name="Text">What happened.</param>
/// <param name="Undo">Takes it back, or null when it cannot be. Called at most once, on a background thread.</param>
public sealed record ApprovalOutcome(bool Ok, string Text, Func<ApprovalOutcome>? Undo = null);

public enum ApprovalState
{
    /// <summary>The person has not answered yet.</summary>
    Waiting,

    /// <summary>The person said no, or there is nobody to ask.</summary>
    Refused,

    /// <summary>A newer question took its place.</summary>
    Withdrawn,

    /// <summary>Allowed, and being done.</summary>
    Running,
    Done,
    Failed,

    /// <summary>Done, and then taken back by the person.</summary>
    Undone
}

/// <summary>A question and what became of it. It does not change; ask <see cref="IApprovalRequests.Find" /> again.</summary>
/// <param name="Id">The number to ask for it with.</param>
/// <param name="Question">What the person reads.</param>
/// <param name="State">How far it is.</param>
/// <param name="Text">Why it was refused, or how it went.</param>
/// <param name="CanUndo">Whether <see cref="IApprovalRequests.Undo" /> can take it back.</param>
public sealed record ApprovalRequest(int Id, ApprovalQuestion Question, ApprovalState State, string Text = "", bool CanUndo = false);
