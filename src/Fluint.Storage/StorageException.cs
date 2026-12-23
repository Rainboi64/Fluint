//
// StorageException.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Storage;

/// <summary>
///     The database file exists and is readable, but this program must not use it as it is: it belongs to
///     something else, it was written by a newer version of Fluint, or one of its migrations failed.
/// </summary>
public class StorageException : Exception
{
    public StorageException(string message) : base(message)
    {
    }

    public StorageException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
