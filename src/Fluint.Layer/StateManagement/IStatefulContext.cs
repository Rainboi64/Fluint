// 
// IStatefulContext.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.StateManagement;

[Initialization(InitializationMethod.Scoped)]
public interface IStatefulContext : IModule
{
    /// <summary>Stores <paramref name="state" /> on this context, replacing a state of the same type.</summary>
    void AddState<T>(T state) where T : IState;

    T GetState<T>() where T : IState;

    /// <summary>Removes the state of type <typeparamref name="T" />, if there is one.</summary>
    void RemoveState<T>() where T : IState;
}