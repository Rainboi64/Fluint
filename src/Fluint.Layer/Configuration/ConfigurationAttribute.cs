//
// ConfigurationAttribute.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Configuration;

[AttributeUsage(AttributeTargets.Class)]
public class ConfigurationAttribute : Attribute
{
    public ConfigurationAttribute(string title, string description, string location)
    {
        Title = title;
        Description = description;
        Location = location;
    }

    public ConfigurationAttribute(string title, string description) : this(title, description, "")
    {
    }

    public ConfigurationAttribute(string location) : this("", "", location)
    {
    }

    public string Title
    {
        get;
        set;
    }

    public string Description
    {
        get;
        set;
    }

    public string Location
    {
        get;
        set;
    }

    /// <summary>
    ///     What the class was called before, or empty. The settings of a person are in a file with the name of the
    ///     class, and would be lost when it gets another one.
    /// </summary>
    public string FormerName
    {
        get;
        set;
    } = "";
}