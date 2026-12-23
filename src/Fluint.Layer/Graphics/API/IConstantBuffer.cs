//
// IConstantBuffer.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     A small block of values (matrices, colours) shared by every vertex and pixel of a draw.
/// </summary>
public interface IConstantBuffer : IDisposable
{
    int SizeInBytes
    {
        get;
    }

    /// <summary>
    ///     Writes the buffer immediately. Because command lists are deferred, this affects every draw that has been
    ///     recorded but not yet submitted. To change the contents between two draws of one list, record the change
    ///     with <see cref="ICommandList.UpdateConstantBuffer{T}" /> instead.
    /// </summary>
    void UpdateBuffer<T>(T constants) where T : unmanaged;
}
