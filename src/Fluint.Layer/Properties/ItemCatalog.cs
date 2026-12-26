//
// ItemCatalog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Layer.Properties;

/// <summary>Makes the properties of a level out of what describes them. <see cref="IItemProperties" /> gives them to everybody else.</summary>
public static class ItemCatalog
{
    /// <summary>In front of the name of a value that an object has for itself, and that no class describes.</summary>
    public const string Own = "own.";

    /// <summary>In front of the name of a setting that a script on the object has.</summary>
    public const string Setting = "setting.";

    private const string Prefix = "fluint.";
    private static readonly string[] Kinds = ["number", "truth", "text", "color"];

    /// <summary>What every thing has.</summary>
    public static IEnumerable<ItemProperty> Common()
    {
        yield return Basic("exists", "Whether it is there at all. It no longer is when a script has taken it away.", ValueKind.Truth, _ => PropertyValue.Of(true));
        yield return Basic("name", "What it is called.", ValueKind.Text, item => PropertyValue.Of(item.Name));
        yield return Basic("place", "Where the middle of it is, and how it is turned.", ValueKind.Place, item => PropertyValue.Of(item.Place), (_, value) => new ItemChange.Put(value.Place));
        yield return Basic("visible", "Whether it is there. What is hidden also collides with nothing.", ValueKind.Truth, item => PropertyValue.Of(!item.IsHidden), (_, value) => new ItemChange.Hide(!value.IsTrue));
        yield return Side("wide", "Its size from left to right, along its own axis.", size => size.X, (size, side) => size with { X = side });
        yield return Side("high", "Its size from the bottom to the top, along its own axis.", size => size.Y, (size, side) => size with { Y = side });
        yield return Side("deep", "Its size from the front to the back, along its own axis.", size => size.Z, (size, side) => size with { Z = side });
        yield return Basic("material", "What its faces are made of.", ValueKind.Text, item => HasSize(item) ? PropertyValue.Of(item.Material) : null, (_, value) => new ItemChange.Paint(value.Text), HasSize);
        yield return Basic("class", "What it means to the game, such as trigger. Empty for nothing.", ValueKind.Text, item => PropertyValue.Of(item.Class), (item, value) => new ItemChange.Act(value.Text, item.Properties));
        foreach (var property in Measured<JointNow>("joint", "Joint", JointUnits.Moves, (info, item) => info with { Unit = info.Name == "at" ? JointUnits.Place(item) : info.Name == "speed" ? JointUnits.Speed(item) : JointUnits.Force(item) })
                     .Concat(Measured<GoingNow>("going", "Movement", HasSize)))
        {
            yield return property;
        }

        yield return Basic("going.along", "Its place, turned to where it goes.", ValueKind.Place, item => item.TryGet<GoingNow>(out var now)
            ? PropertyValue.Of(now.Way == Vector3.Zero ? item.Place : item.Place with { Rotation = Pose.RotationAlong((Double3)now.Way, item.Place.Rotation) }) : null, fits: HasSize, part: "Movement");
        yield return Basic("group", "The group it is in, or empty.", ValueKind.Text, item => PropertyValue.Of(item.Group));
    }

    /// <summary>The components of a level, with whether an item has them and with each of their values.</summary>
    /// <param name="onProblem">Gets to know when the values of a component cannot be described, and which one it is.</param>
    public static IEnumerable<ItemProperty> OfComponents(Action<Type, string>? onProblem = null)
    {
        foreach (var (name, type) in ComponentTypes.WithPrefix(Prefix))
        {
            IReadOnlyList<ItemProperty> own;
            try
            {
                own = (IReadOnlyList<ItemProperty>)typeof(ItemCatalog).GetMethod(nameof(OfComponent), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type)
                    .Invoke(null, [name[Prefix.Length..]])!;
            }
            catch (TargetInvocationException exception) when (exception.InnerException is ValueException problem)
            {
                onProblem?.Invoke(type, problem.Message);
                continue;
            }

            foreach (var property in own)
            {
                yield return property;
            }
        }
    }

    /// <summary>The values that the entities of a class have.</summary>
    public static IEnumerable<ItemProperty> OfClass(EntityForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var title = ValueInfo.InWords(form.ClassName.Replace('-', ' '));
        foreach (var info in DescribedValues.Of(form.Values).Values)
        {
            var initial = info.Default is { } json ? Read(info.Kind, json) : null;
            yield return new ItemProperty($"{form.ClassName}.{info.Name}", title, info, item => item.Class == form.ClassName,
                item => item.Class != form.ClassName ? null : item.Properties[info.Name] is { } own && Read(info.Kind, own) is { } value ? value : initial,
                (item, value) => item.Class == form.ClassName ? new ItemChange.Act(item.Class, item.Properties.With(info.Name, Write(info.Kind, value))) : null);
        }
    }

    /// <summary>A value that an object has for itself, by its name: <c>own.wood</c> for a number, and with the kind behind it for another one: <c>own.label:text</c>.</summary>
    /// <returns>Null when that is no such name.</returns>
    public static ItemProperty? OfItself(string name)
    {
        return KindIn(Own, name) is not var (key, kind) ? null : new ItemProperty(name, "Its own values", new ValueInfo(key, ValueInfo.InWords(key), "A value that it has for itself.", kind, null), HasRole, item => item.Properties[key] is { } json ? Read(kind, json) : null,
            (item, value) => new ItemChange.Act(item.Class.Length == 0 ? "thing" : item.Class, item.Properties.With(key, Write(kind, value))));
    }

    /// <summary>A setting of a script on an object, or in a copy of a prefab, by its name: <c>setting.Open</c> for a number, and with the kind behind it for another one: <c>setting.Locked:truth</c>.</summary>
    /// <returns>Null when that is no such name.</returns>
    public static ItemProperty? OfSetting(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return KindIn(Setting, name) is var (key, kind) ? SettingOf(name, new ValueInfo(key, key, "A setting of a script that it has.", kind, null), null, null) : null;
    }

    /// <summary>The settings that the scripts of an item have.</summary>
    /// <param name="settings">What <see cref="ILevelScripts.SettingsOf" /> says of it.</param>
    public static IEnumerable<ItemProperty> OfSettings(IReadOnlyList<ActorSetting> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var same in settings.GroupBy(setting => setting.Variable.Name, StringComparer.Ordinal))
        {
            if (ScriptSettings.Describe(same.First().Variable) is not { } info)
            {
                continue;
            }

            var word = info.Kind switch { ValueKind.Truth => ":truth", ValueKind.Text => ":text", ValueKind.Color => ":color", _ => "" };
            yield return SettingOf(Setting + same.Key + word, info with { IsOptional = false }, same.First().Value ?? info.Default, [.. same.Where(setting => setting.Object.Length == 0).Select(setting => setting.Number)]);
        }
    }

    // Without the numbers of the scripts that have it, those are meant that say something about it already.
    private static ItemProperty SettingOf(string name, ValueInfo info, string? now, int[]? numbers)
    {
        return new ItemProperty(name, "Settings of its scripts", info, item => item.TryGet<ObjectScripts>(out _) || item.TryGet<PrefabLink>(out _),
            item => (now ?? (item.TryGet<CopySettings>(out var own) ? own.Values[info.Name] : null) ?? (item.TryGet<ObjectScripts>(out var scripts) ? scripts.Items.Select(script => script.Settings[info.Name]).FirstOrDefault(json => json != null) : null)) is { } json
                ? Read(info.Kind, json) : null,
            (item, value) =>
            {
                var json = Write(info.Kind, value);
                if (item.TryGet<PrefabLink>(out _))
                {
                    item.TryGet<CopySettings>(out var own);
                    return new ItemChange.Have(typeof(CopySettings), new CopySettings(own.Values.With(info.Name, json)));
                }

                return !item.TryGet<ObjectScripts>(out var scripts) ? null
                    : new ItemChange.Have(typeof(ObjectScripts), new ObjectScripts([.. scripts.Items.Select((script, i) => numbers?.Contains(i) ?? script.Settings[info.Name] != null ? script with { Settings = script.Settings.With(info.Name, json) } : script)]));
            }) { Setting = info.Name };
    }

    private static (string Key, ValueKind Kind)? KindIn(string start, string name)
    {
        if (!name.StartsWith(start, StringComparison.Ordinal))
        {
            return null;
        }

        var end = name.LastIndexOf(':');
        var (key, word) = end < 0 ? (name[start.Length..], "number") : (name[start.Length..end], name[(end + 1)..]);
        return string.IsNullOrWhiteSpace(key) || !Kinds.Contains(word) ? null
            : (key, word switch { "truth" => ValueKind.Truth, "text" => ValueKind.Text, "color" => ValueKind.Color, _ => ValueKind.Number });
    }

    /// <summary>The values that an item has for itself, and that its class does not describe.</summary>
    /// <param name="item">Which one.</param>
    /// <param name="form">Its class, if that is described.</param>
    public static IEnumerable<ItemProperty> OfItself(IItem item, EntityForm? form)
    {
        ArgumentNullException.ThrowIfNull(item);
        var known = form == null ? [] : DescribedValues.Of(form.Values).Values.Select(info => info.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (name, json) in item.Properties)
        {
            var kind = known.Contains(name) ? null
                : json is "true" or "false" ? ":truth"
                : json.StartsWith('"') ? Read(ValueKind.Color, json) != null ? ":color" : ":text"
                : Read(ValueKind.Number, json) != null ? "" : null;
            if (kind != null && OfItself(Own + name + kind) is { } property)
            {
                yield return property;
            }
        }
    }

    private static bool HasRole(IItem item)
    {
        return item.Class.Length > 0 || HasSize(item);
    }

    private static bool HasSize(IItem item)
    {
        return item.Size != Vector3.Zero;
    }

    private static ItemProperty Basic(string name, string about, ValueKind kind, Func<IItem, PropertyValue?> read, Func<IItem, PropertyValue, ItemChange?>? change = null, Func<IItem, bool>? fits = null, string part = "")
    {
        return new ItemProperty(name, part, new ValueInfo(name, ValueInfo.InWords(name[(name.IndexOf('.') + 1)..]), about, kind, null), fits ?? (_ => true), read, change)
        {
            WhyFixed = change == null ? "It only tells what is so in the level." : null
        };
    }

    private static ItemProperty Side(string name, string about, Func<Vector3, float> side, Func<Vector3, float, Vector3> with)
    {
        var info = new ValueInfo(name, ValueInfo.InWords(name), about, ValueKind.Number, null) { Unit = "m", Min = 0.001, Step = 0.05 };
        return new ItemProperty(name, "", info, HasSize, item => HasSize(item) ? PropertyValue.Of(side(item.Size)) : null, (item, value) => HasSize(item) ? new ItemChange.Grow(with(item.Size, (float)value.Number)) : null);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Components
    // ---------------------------------------------------------------------------------------------------------

    private static IReadOnlyList<ItemProperty> OfComponent<T>(string name) where T : struct
    {
        var described = DescribedValues.Of(typeof(T));
        var part = (object)default(T) as IItemPart;
        if (described.Values.Count == 0 && part == null)
        {
            return [];
        }

        var initial = (T)described.CreateDefault();
        var title = part?.Title ?? ValueInfo.InWords(name);
        var fits = part == null ? (Func<IItem, bool>)Has : part.Fits;
        var all = new List<ItemProperty>();
        if (part != null)
        {
            all.Add(new ItemProperty(name, title, new ValueInfo(name, title, part.About, ValueKind.Truth, "false"), fits, item => PropertyValue.Of(Has(item)),
                (item, value) => part.Fits(item) ? new ItemChange.Have(typeof(T), !value.IsTrue ? null : item.TryGet<T>(out var now) ? now : initial) : null) { WhyFixed = part.WhyFixed(null) });
        }

        foreach (var info in described.Values)
        {
            var property = typeof(T).GetProperties().First(property => JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name) == info.Name);
            var (get, set) = (Getter<T>(property), Setter<T>(property));
            all.Add(new ItemProperty($"{name}.{info.Name}", title, info, fits, item => item.TryGet<T>(out var now) ? get(now) : null,
                (item, value) => item.TryGet<T>(out var now) ? new ItemChange.Have(typeof(T), set(now, value), part?.Ends(info.Name, item))
                    : part?.Fits(item) == true ? new ItemChange.Have(typeof(T), set(initial, value), part.Ends(info.Name, item)) : null,
                part == null ? null : item => part.Describe(info, item)) { WhyFixed = part?.WhyFixed(info.Name) });
        }

        return all;

        static bool Has(IItem item)
        {
            return item.TryGet<T>(out _);
        }
    }

    private static IEnumerable<ItemProperty> Measured<T>(string name, string title, Func<IItem, bool> fits, Func<ValueInfo, IItem, ValueInfo>? describe = null) where T : struct
    {
        foreach (var info in DescribedValues.Of(typeof(T)).Values)
        {
            var get = Getter<T>(typeof(T).GetProperties().First(property => JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name) == info.Name));
            yield return new ItemProperty($"{name}.{info.Name}", title, info, fits, item => item.TryGet<T>(out var now) ? get(now) : null, null, describe == null ? null : item => describe(info, item)) { WhyFixed = "It only tells what is measured." };
        }
    }

    // As code and not by reflection, because a script can ask thousands of times in a second.
    private static Func<T, PropertyValue?> Getter<T>(PropertyInfo property)
    {
        var part = Expression.Parameter(typeof(T), "part");
        return Expression.Lambda<Func<T, PropertyValue?>>(Expression.Call(typeof(ItemCatalog), nameof(ToValue), [property.PropertyType], Expression.Property(part, property)), part).Compile();
    }

    private static Func<T, PropertyValue, T> Setter<T>(PropertyInfo property)
    {
        var (part, value) = (Expression.Parameter(typeof(T), "part"), Expression.Parameter(typeof(PropertyValue), "value"));
        return Expression.Lambda<Func<T, PropertyValue, T>>(Expression.Block(Expression.Assign(Expression.Property(part, property), Expression.Call(typeof(ItemCatalog), nameof(FromValue), [property.PropertyType], value)), part), part, value).Compile();
    }

    private static PropertyValue? ToValue<T>(T value)
    {
        return value switch
        {
            null => null,
            float number => PropertyValue.Of(Shortest(number)),
            double number => PropertyValue.Of(number),
            bool truth => PropertyValue.Of(truth),
            string text => PropertyValue.Of(text),
            MaterialColor color => PropertyValue.Of(ScriptColor.From(color)),
            Enum choice => PropertyValue.Of(JsonNamingPolicy.SnakeCaseLower.ConvertName(choice.ToString())),
            IConvertible number => PropertyValue.Of(number.ToDouble(CultureInfo.InvariantCulture)),
            _ => throw new ValueException($"A {typeof(T).Name} cannot be a property.")
        };
    }

    private static T FromValue<T>(PropertyValue value)
    {
        if (typeof(T) == typeof(float))
        {
            return (T)(object)(float)value.Number;
        }

        if (typeof(T) == typeof(double))
        {
            return (T)(object)value.Number;
        }

        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)(type == typeof(float) ? (float)value.Number
            : type == typeof(bool) ? value.IsTrue
            : type == typeof(string) ? value.Text
            : type == typeof(MaterialColor) ? value.Color.ToMaterialColor()
            : type.IsEnum ? Enum.Parse(type, Enum.GetNames(type).First(name => JsonNamingPolicy.SnakeCaseLower.ConvertName(name) == value.Text))
            : Convert.ChangeType(Math.Round(value.Number), type, CultureInfo.InvariantCulture));
    }

    // 0.1 as it was typed, and not what is left of it in a small number.
    private static double Shortest(float number)
    {
        return float.IsFinite(number) && number != MathF.Truncate(number) ? (double)(decimal)number : number;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Values that are kept as JSON
    // ---------------------------------------------------------------------------------------------------------

    private static PropertyValue? Read(ValueKind kind, string json)
    {
        if (kind is ValueKind.Number or ValueKind.WholeNumber)
        {
            return double.TryParse(json.Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? PropertyValue.Of(number) : null;
        }

        return kind switch
        {
            ValueKind.Truth => json == "true" ? PropertyValue.Of(true) : json == "false" ? PropertyValue.Of(false) : null,
            ValueKind.Color => ScriptTypes.Read(ScriptTypes.Color, EntityForm.ColorIn(json)) is ScriptColor color ? PropertyValue.Of(color) : null,
            _ => ScriptTypes.Read(ScriptTypes.Text, json) is string text ? PropertyValue.Of(text) : null
        };
    }

    private static string Write(ValueKind kind, PropertyValue value)
    {
        return kind switch
        {
            ValueKind.Number => ScriptTypes.Write(value.Number),
            ValueKind.WholeNumber => ScriptTypes.Write(Math.Round(value.Number)),
            ValueKind.Truth => value.IsTrue ? "true" : "false",
            ValueKind.Color => ScriptTypes.Write(value.Color),
            _ => ScriptTypes.Write(value.Text)
        };
    }
}
