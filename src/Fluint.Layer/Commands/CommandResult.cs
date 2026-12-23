// 
// CommandResult.cs
// 
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

/// <summary>
///     What a command gives back. It has two parts because it has two kinds of reader:
///     <see cref="Message" /> is a sentence or a table for a person, <see cref="Data" /> is the same answer as
///     values a program (or an AI agent) can use without parsing text.
/// </summary>
public sealed class CommandResult
{
    public CommandResult(CommandStatus status, object data = null, string message = null)
    {
        Status = status;
        Data = data;
        Message = message;
    }

    public CommandStatus Status
    {
        get;
    }

    /// <summary>
    ///     The answer as data, or null. It must be serialisable to JSON: numbers, strings, booleans, arrays,
    ///     and objects made of those (an anonymous object or a record is the easy way). Not a live editor
    ///     object such as a mesh or a window.
    /// </summary>
    public object Data
    {
        get;
    }

    /// <summary>
    ///     Text for a person: what the console prints. For a failure, the reason. May be null when
    ///     <see cref="Data" /> says it all; the console then prints the data as JSON.
    /// </summary>
    public string Message
    {
        get;
    }

    /// <summary>
    ///     A picture that belongs to the answer, or null. Callers that can show pictures get it as one; the
    ///     console only prints <see cref="Message" />, so say there where the picture was saved.
    /// </summary>
    public CommandImage Image
    {
        get;
        init;
    }

    /// <summary>It worked and there is nothing to report.</summary>
    public static CommandResult Success => new(CommandStatus.Success);

    public static CommandResult Failure => new(CommandStatus.Failure);

    /// <summary>Nothing ran: an empty line, a comment.</summary>
    public static CommandResult Unknown => new(CommandStatus.Unknown);

    /// <summary>It worked, and here is the answer.</summary>
    public static CommandResult Ok(object data, string message = null)
    {
        return new CommandResult(CommandStatus.Success, data, message);
    }

    /// <summary>It worked; <paramref name="message" /> tells a person what happened.</summary>
    public static CommandResult Text(string message)
    {
        return new CommandResult(CommandStatus.Success, null, message);
    }

    /// <summary>It did not work; <paramref name="message" /> says why, in words the caller can act on.</summary>
    public static CommandResult Error(string message)
    {
        return new CommandResult(CommandStatus.Failure, null, message);
    }

    public override string ToString()
    {
        return $"[{Status}] : [{Message ?? Data}]";
    }
}

/// <summary>A picture in a <see cref="CommandResult" />.</summary>
/// <param name="Content">The contents of the image file.</param>
/// <param name="MediaType">Its format, for example <c>image/png</c>.</param>
public sealed record CommandImage(byte[] Content, string MediaType = "image/png");
