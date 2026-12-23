//
// IPanelWorkspace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.UI.Panels;

/// <summary>An arrangement of panels for one kind of work, which comes with Fluint. Every class that implements this is found by the module scan.</summary>
/// <remarks>The person may change it and get it back with "Reset layout". What they save under a name of their own is not one of these.</remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IPanelWorkspace : IModule
{
    /// <summary>Unique and never translated: <c>modelling</c>.</summary>
    string Id
    {
        get;
    }

    /// <summary>What the person sees. Goes through <see cref="Localization.ILocalizationManager" />.</summary>
    string Title
    {
        get;
    }

    /// <summary>The lowest is the one a new person starts with.</summary>
    int Order
    {
        get;
    }

    PanelArrangement Arrangement
    {
        get;
    }
}
