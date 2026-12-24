//
// CommandParameter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Fluint.Layer.Commands;

/// <summary>
///     The kinds of value a parameter can hold. The list is short on purpose: each kind has one spelling on
///     the console, one in JSON and one in a JSON Schema, so every caller sees the same thing.
/// </summary>
public enum CommandParameterKind
{
    /// <summary>Text. C# <c>string</c>.</summary>
    String,

    /// <summary>A whole number. C# <c>int</c> or <c>long</c>.</summary>
    Integer,

    /// <summary>A number with a fraction. C# <c>float</c> or <c>double</c>.</summary>
    Number,

    /// <summary>True or false. C# <c>bool</c>. The console also accepts on/off, yes/no and 1/0.</summary>
    Boolean,

    /// <summary>One word out of a fixed list. A C# <c>enum</c>.</summary>
    Enum,

    /// <summary>Text that is a path to a file or a folder.</summary>
    FilePath,

    /// <summary>
    ///     JSON as text. A caller that speaks JSON gives the object or list itself; the same thing written into a
    ///     string is accepted too, which is all a console can do. C# <c>string</c>.
    /// </summary>
    Json
}

/// <summary>
///     One parameter of a command: plain data that describes it. Usually produced from a property marked with
///     <see cref="ParameterAttribute" />; a command that builds its descriptor by hand creates these itself.
/// </summary>
public sealed record CommandParameter
{
    public required string Name
    {
        get;
        init;
    }

    public required CommandParameterKind Kind
    {
        get;
        init;
    }

    public string Description
    {
        get;
        init;
    } = "";

    /// <summary>True when the parameter holds a list of <see cref="Kind" /> values.</summary>
    public bool IsArray
    {
        get;
        init;
    }

    public bool Required
    {
        get;
        init;
    }

    /// <summary>The value an optional parameter has when it is left out, or null when it has none.</summary>
    public object Default
    {
        get;
        init;
    }

    /// <summary>The allowed words of an <see cref="CommandParameterKind.Enum" /> parameter.</summary>
    public IReadOnlyList<string> EnumValues
    {
        get;
        init;
    } = [];

    public double? Minimum
    {
        get;
        init;
    }

    public double? Maximum
    {
        get;
        init;
    }

    /// <inheritdoc cref="ParameterAttribute.Rest" />
    public bool Rest
    {
        get;
        init;
    }

    /// <summary>
    ///     The C# type of one value after binding: <c>int</c>, <c>float</c>, an enum type and so on. Null means
    ///     the natural type of <see cref="Kind" />: <c>string</c>, <c>long</c>, <c>double</c>, <c>bool</c>, and
    ///     <c>string</c> for an enum.
    /// </summary>
    public Type ValueType
    {
        get;
        init;
    }

    /// <summary>The property the value is written to, when the parameter came from an arguments class.</summary>
    internal PropertyInfo Property
    {
        get;
        init;
    }

    /// <summary>
    ///     The same with nothing of the module that declared it, for whoever keeps it longer than one call. Otherwise the module could not
    ///     leave the memory when it is replaced.
    /// </summary>
    public CommandParameter Detached()
    {
        return this with { ValueType = ValueType?.IsPrimitive == true ? ValueType : null, Property = null, Default = Default is Array ? null : Convert.ToString(Default, CultureInfo.InvariantCulture) };
    }

    /// <summary>The C# type one bound value has.</summary>
    public Type ElementType => ValueType ?? Kind switch
    {
        CommandParameterKind.Integer => typeof(long),
        CommandParameterKind.Number => typeof(double),
        CommandParameterKind.Boolean => typeof(bool),
        _ => typeof(string)
    };

    /// <summary>The word for the type shown in <c>help</c>: "number", "integer[]", "vertex|edge|face".</summary>
    public string TypeName
    {
        get
        {
            var name = Kind switch
            {
                CommandParameterKind.String => "string",
                CommandParameterKind.Integer => "integer",
                CommandParameterKind.Number => "number",
                CommandParameterKind.Boolean => "boolean",
                CommandParameterKind.FilePath => "path",
                CommandParameterKind.Json => "json",
                CommandParameterKind.Enum => string.Join('|', EnumValues),
                _ => Kind.ToString()
            };

            return IsArray ? name + "[]" : name;
        }
    }
}
