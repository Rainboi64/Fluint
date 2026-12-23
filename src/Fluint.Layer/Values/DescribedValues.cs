//
// DescribedValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Values;

/// <summary>
///     The values of a record or class that are marked with <see cref="ValueAttribute" />: what they are, and reading, checking
///     and setting them by name.
/// </summary>
/// <remarks>
///     <para>
///         Values come and go as JSON, because that is what files, commands, panels and undo steps have in common. The object
///         itself is boxed; <see cref="Set" /> changes the one it is given, also when it is a struct.
///     </para>
///     <para>
///         <b>Do not keep it</b> longer than the type may live. It refers to the type, and one from a module has to go when the
///         module is replaced. Make a new one when it is needed; that is cheap. <see cref="Values" /> can be kept.
///     </para>
///     <para>
///         It does not use a JSON library for the objects: those remember every type they have seen, for good.
///     </para>
/// </remarks>
public sealed class DescribedValues
{
    /// <summary>The longest text a value can be.</summary>
    public const int LongestText = 1000;

    private readonly Dictionary<string, (ValueInfo Info, PropertyInfo Property)> _byName = new(StringComparer.Ordinal);
    private readonly ConstructorInfo? _constructor;
    private readonly Type _type;

    private DescribedValues(Type type, Func<string, IReadOnlyList<string>?>? choicesOf)
    {
        _type = type;
        var properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.GetIndexParameters().Length == 0)
            .ToDictionary(property => property.Name);

        // The constructor of a record has a parameter for each of its properties, and the attributes are there.
        _constructor = type.GetConstructors().Where(constructor => constructor.GetParameters() is { Length: > 0 } parameters && parameters.All(parameter =>
                properties.TryGetValue(parameter.Name!, out var property) && property.PropertyType == parameter.ParameterType))
            .MaxBy(constructor => constructor.GetParameters().Length);
        var marked = (_constructor?.GetParameters() ?? []).Select(parameter => (Property: properties[parameter.Name!], Mark: parameter.GetCustomAttribute<ValueAttribute>()))
            .Where(item => item.Mark != null).ToList();
        marked.AddRange(properties.Values.Where(property => marked.All(item => item.Property != property)).Select(property => (property, property.GetCustomAttribute<ValueAttribute>()))
            .Where(item => item.Item2 != null).OrderBy(item => item.Item2!.Line));

        var defaults = CreateDefault();
        var infos = new List<ValueInfo>();
        foreach (var (property, mark) in marked)
        {
            if (!property.CanWrite || !property.CanRead)
            {
                throw Undescribable(property, "cannot be read and set");
            }

            var info = Describe(property, mark!, property.GetValue(defaults), choicesOf);
            if (!_byName.TryAdd(info.Name, (info, property)))
            {
                throw Undescribable(property, "has the same name as another value");
            }

            infos.Add(info);
        }

        Values = infos;
    }

    /// <summary>In the order of the source.</summary>
    public IReadOnlyList<ValueInfo> Values
    {
        get;
    }

    /// <param name="type">A record, a struct, or a class that can be made without parameters.</param>
    /// <param name="choicesOf">
    ///     Gets what stands in <see cref="ValueAttribute.ChoicesFrom" /> and answers what there is now, or null when it does not
    ///     know. With an answer, nothing else is accepted for the value.
    /// </param>
    /// <exception cref="ValueException">Its values cannot be described. The message is for whoever wrote it.</exception>
    public static DescribedValues Of(Type type, Func<string, IReadOnlyList<string>?>? choicesOf = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new DescribedValues(type, choicesOf);
    }

    /// <summary>A new object with the defaults from the code. (<c>new Burnable()</c> has only zeros, because C# ignores them there.)</summary>
    public object CreateDefault()
    {
        try
        {
            return _constructor == null
                ? Activator.CreateInstance(_type)!
                : _constructor.Invoke([.. _constructor.GetParameters().Select(DefaultOf)]);
        }
        catch (Exception exception) when (exception is TargetInvocationException or MemberAccessException or ArgumentException)
        {
            throw new ValueException($"A {_type.Name} with its defaults cannot be made: {exception.GetBaseException().Message}");
        }
    }

    private static object? DefaultOf(ParameterInfo parameter)
    {
        var value = parameter.HasDefaultValue ? parameter.DefaultValue : parameter.ParameterType == typeof(string) ? "" : null;
        // The default of an enumeration that may be missing comes back as a plain number.
        return value != null && Nullable.GetUnderlyingType(parameter.ParameterType) is { IsEnum: true } type ? Enum.ToObject(type, value) : value;
    }

    public ValueInfo? Find(string name)
    {
        return _byName.TryGetValue(name, out var found) ? found.Info : null;
    }

    /// <summary>A value of an object as JSON, or null when it has none.</summary>
    /// <exception cref="ValueException">There is no such value.</exception>
    public string? Get(object target, string name)
    {
        return Write(Need(name).Property.GetValue(target));
    }

    /// <summary>Sets a value of an object, if it is allowed.</summary>
    /// <param name="target">The object. A struct has to be boxed, and the box is changed.</param>
    /// <param name="name">The name of the value.</param>
    /// <param name="json">The new value; <c>null</c> for none.</param>
    /// <returns>Null, or why it is not allowed, as a sentence. Then nothing has changed.</returns>
    /// <exception cref="ValueException">There is no such value.</exception>
    public string? Set(object target, string name, JsonElement json)
    {
        var (info, property) = Need(name);
        var problem = Read(info, property.PropertyType, json, out var value);
        if (problem != null)
        {
            return problem;
        }

        try
        {
            property.SetValue(target, value);
            return null;
        }
        catch (TargetInvocationException exception)
        {
            return $"{name} cannot be {Shown(json)}. {exception.GetBaseException().Message}";
        }
    }

    /// <summary>Whether a value would be allowed.</summary>
    /// <returns>Null, or why not, as a sentence.</returns>
    /// <exception cref="ValueException">There is no such value.</exception>
    public string? Check(string name, JsonElement json)
    {
        var (info, property) = Need(name);
        return Read(info, property.PropertyType, json, out _);
    }

    /// <summary>
    ///     Reads what a person typed: <c>0,7</c> and <c>3 s</c> are numbers, a text needs no quotes, and nothing at all means no
    ///     value where there may be none.
    /// </summary>
    /// <returns>The value as JSON, checked, and as short as it can be written.</returns>
    /// <exception cref="ValueException">It is not allowed, or there is no such value.</exception>
    public string Parse(string name, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (info, property) = Need(name);
        var word = text.Trim();
        string? json = null;
        if (word.Length == 0 && info.IsOptional)
        {
            json = "null";
        }
        else if (info.Kind is ValueKind.Number or ValueKind.WholeNumber)
        {
            word = info.Unit is { Length: > 0 } unit && word.EndsWith(unit, StringComparison.OrdinalIgnoreCase) ? word[..^unit.Length].TrimEnd() : word;
            // A comma is what a German or Arabic keyboard has beside the zero.
            if (long.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
            {
                json = whole.ToString(CultureInfo.InvariantCulture);
            }
            else if (double.TryParse(word.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
            {
                json = number.ToString("R", CultureInfo.InvariantCulture);
            }
        }
        else if (info.Kind == ValueKind.Truth)
        {
            json = bool.TryParse(word, out var truth) ? truth ? "true" : "false" : null;
        }
        else
        {
            json = Quoted(info.Kind == ValueKind.Text ? text : word);
        }

        json ??= Quoted(text); // Never allowed for these kinds, so that the message has what was typed.
        using var document = JsonDocument.Parse(json);
        return Read(info, property.PropertyType, document.RootElement, out var value) is { } problem ? throw new ValueException(problem) : Write(value) ?? "null";
    }

    private (ValueInfo Info, PropertyInfo Property) Need(string name)
    {
        return _byName.TryGetValue(name, out var found) ? found
            : throw new ValueException($"There is no value \"{name}\". There {(Values.Count == 0 ? "are none" : $"are: {string.Join(", ", Values.Select(value => value.Name))}")}.");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Describing
    // ---------------------------------------------------------------------------------------------------------

    private static ValueInfo Describe(PropertyInfo property, ValueAttribute mark, object? initial, Func<string, IReadOnlyList<string>?>? choicesOf)
    {
        var name = JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name);
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var kind = KindOf(type, mark) ?? throw Undescribable(property, $"is a {type.Name}, which a value cannot be");
        var isNumber = kind is ValueKind.Number or ValueKind.WholeNumber;
        if ((!isNumber && ((OrNull(mark.Min) ?? OrNull(mark.Max) ?? OrNull(mark.Step)) != null || mark.Unit != null))
            || (type != typeof(string) && (mark.Files != null || mark.ChoicesFrom != null)))
        {
            throw Undescribable(property, $"is a {type.Name}, for which one of its limits has no meaning");
        }

        if (mark.Min > mark.Max || mark.Step <= 0)
        {
            throw Undescribable(property, "has limits that leave nothing");
        }

        var info = new ValueInfo(name, string.IsNullOrWhiteSpace(mark.Title) ? InWords(name) : mark.Title, mark.Description, kind, Write(initial))
        {
            IsOptional = initial == null || Nullable.GetUnderlyingType(property.PropertyType) != null,
            Min = OrNull(mark.Min), Max = OrNull(mark.Max), Step = OrNull(mark.Step), Unit = mark.Unit,
            Choices = type.IsEnum ? [.. Enum.GetNames(type).Select(JsonNamingPolicy.SnakeCaseLower.ConvertName)] : null,
            ChoicesFrom = mark.ChoicesFrom,
            Endings = mark.Files
        };
        if (info.Default != null)
        {
            using var json = JsonDocument.Parse(info.Default);
            // An empty text means "not chosen yet", so it need not be a file.
            if (info.Default != "\"\"" && Read(info, property.PropertyType, json.RootElement, out _) is { } problem)
            {
                throw Undescribable(property, $"has a default that is not allowed: {problem}");
            }
        }

        return mark.ChoicesFrom is { } source && choicesOf?.Invoke(source) is { } choices ? info with { Choices = [.. choices] } : info;

        static double? OrNull(double number)
        {
            return double.IsNaN(number) ? null : number;
        }
    }

    private static ValueKind? KindOf(Type type, ValueAttribute mark)
    {
        return type.IsEnum ? ValueKind.Choice
            : type == typeof(MaterialColor) ? ValueKind.Color
            : Type.GetTypeCode(type) switch
            {
                TypeCode.Single or TypeCode.Double => ValueKind.Number,
                TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 => ValueKind.WholeNumber,
                TypeCode.Boolean => ValueKind.Truth,
                TypeCode.String => mark.Files == null ? ValueKind.Text : ValueKind.File,
                _ => null
            };
    }

    private static ValueException Undescribable(PropertyInfo property, string reason)
    {
        return new ValueException($"The value {property.Name} of {property.DeclaringType!.Name} {reason}.");
    }

    // "max_heat" is "Max heat".
    private static string InWords(string name)
    {
        var words = name.Replace('_', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Reading and writing
    // ---------------------------------------------------------------------------------------------------------

    private static string? Read(ValueInfo info, Type type, JsonElement json, out object? value)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        value = json.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False when info.Kind == ValueKind.Truth => json.GetBoolean(),
            JsonValueKind.Number when info.Kind == ValueKind.Number => ToNumber(info, type, json),
            JsonValueKind.Number when info.Kind == ValueKind.WholeNumber => ToWholeNumber(info, type, json),
            JsonValueKind.String => ToValue(info, type, json),
            _ => null
        };
        return value != null || (info.IsOptional && json.ValueKind == JsonValueKind.Null) ? null
            : $"{info.Name} cannot be {Shown(json)}. It has to be {info.Expected}.";
    }

    private static object? ToNumber(ValueInfo info, Type type, JsonElement json)
    {
        // Compared as it is written: 0.1 as a float is a little more than 0.1.
        if (!json.TryGetDouble(out var number) || !double.IsFinite(number) || number < info.Min || number > info.Max)
        {
            return null;
        }

        return type == typeof(double) ? number : float.IsFinite((float)number) ? (float)number : null;
    }

    private static object? ToWholeNumber(ValueInfo info, Type type, JsonElement json)
    {
        if (!json.TryGetInt64(out var number))
        {
            // 3.0 is a whole number too. Beyond this size a double skips some.
            if (!json.TryGetDouble(out var wide) || !double.IsInteger(wide) || Math.Abs(wide) > 1L << 53)
            {
                return null;
            }

            number = (long)wide;
        }

        try
        {
            return number < info.Min || number > info.Max ? null : Convert.ChangeType(number, type, CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static object? ToValue(ValueInfo info, Type type, JsonElement json)
    {
        string text;
        try
        {
            text = json.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return null; // Half of a character, which JSON can write but which is no text.
        }

        return info.Kind switch
        {
            ValueKind.Color => MaterialColor.TryParse(text, out var color) ? color : null,
            ValueKind.Choice => Enum.GetNames(type).FirstOrDefault(name => string.Equals(JsonNamingPolicy.SnakeCaseLower.ConvertName(name), text, StringComparison.OrdinalIgnoreCase)) is { } name
                ? Enum.Parse(type, name) : null,
            ValueKind.File => text.Length <= LongestText && (info.Endings == null || info.Endings.Any(ending => text.EndsWith(ending, StringComparison.OrdinalIgnoreCase))) ? text : null,
            ValueKind.Text => text.Length <= LongestText && info.Choices?.Contains(text) != false ? text : null,
            _ => null
        };
    }

    private static string? Write(object? value)
    {
        return value switch
        {
            null => null,
            bool truth => truth ? "true" : "false",
            string text => Quoted(text),
            MaterialColor color => Quoted(color.ToString()),
            Enum choice => Quoted(JsonNamingPolicy.SnakeCaseLower.ConvertName(choice.ToString())),
            // A default that is no number is refused by whoever reads this.
            float.NaN or double.NaN or float.PositiveInfinity or float.NegativeInfinity or double.PositiveInfinity or double.NegativeInfinity => "\"not a number\"",
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => throw new ValueException($"A {value.GetType().Name} cannot be a value.")
        };
    }

    private static string Quoted(string text)
    {
        return $"\"{JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"";
    }

    // Files from outside can hold megabytes where a number should be.
    private static string Shown(JsonElement json)
    {
        const int most = 40;
        var text = json.GetRawText();
        return json.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? "a list" : text.Length > most ? $"{text[..most]}…" : text;
    }
}
