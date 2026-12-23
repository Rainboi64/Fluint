//
// IBindingsManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Collections.Generic;

//
// BindingsManager.cs
//
// Copyright (C) 2020 Yaman Alhalabi
//

namespace Fluint.Layer.Input;

/// <summary>
///     an interface for managing keybinds.
/// </summary>
[Initialization(InitializationMethod.Scoped)]
public interface IBindingsManager : IModule
{
    IInputManager InputManager
    {
        get;
        set;
    }

    /// <summary>Level: every key of the binding is down right now. An unknown binding is never held.</summary>
    bool IsHeld(string bindName);

    /// <inheritdoc cref="IsHeld(string)" />
    bool IsHeld(Binding binding);

    /// <summary>
    ///     Edge: the binding fired this frame (see <see cref="Chord.IsJustPressed" />). An unknown binding never fires.
    /// </summary>
    bool IsJustPressed(string bindName);

    /// <inheritdoc cref="IsJustPressed(string)" />
    bool IsJustPressed(Binding binding);

    Binding GetBinding(string bindName);
    IEnumerable<Binding> GetBindings();
    void LoadCollection(string collectionTag);
    IEnumerable<Binding> GetCollection(string tag);
    void SaveCurrentCollection(string tag);
    void LoadBinding(Binding binding);
    void LoadBindings(IEnumerable<Binding> bindings);
}