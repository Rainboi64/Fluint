//
// PatientLimits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Configuration;
using Fluint.Layer.Flows;

namespace Fluint.Tests;

/// <summary>Settings in which a script may take as long as it wants, because the limits in seconds are for people and not for a busy computer.</summary>
/// <param name="waitingThings">As in <see cref="FlowLimits" />.</param>
public sealed class PatientLimits(int waitingThings = 2_000_000) : IConfigurationManager
{
    private readonly FlowLimits _limits = new()
    {
        SecondsPerTick = 10_000, SecondsToGrow = 10_000, SecondsToTry = 10_000, WaitingThings = waitingThings
    };

    public T Get<T>() where T : IConfiguration
    {
        return _limits is T limits ? limits : Activator.CreateInstance<T>();
    }

    public void Add(IConfiguration configuration)
    {
    }

    public void Save()
    {
    }

    public bool Contains<T>() where T : IConfiguration
    {
        return typeof(T) == typeof(FlowLimits);
    }
}
