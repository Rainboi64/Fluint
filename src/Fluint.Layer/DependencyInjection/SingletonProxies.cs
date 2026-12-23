//
// SingletonProxies.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Generates, for a module interface, a class that implements it by passing every call on to the object
///     that is current in a <see cref="SingletonSlot" /> (the "proxy" pattern).
/// </summary>
/// <remarks>
///     <para>For <c>ILogger.Debug(string)</c> the generated method is the equivalent of:</para>
///     <code>
///     var target = _slot.Enter();
///     try { ((ILogger)target.Instance).Debug(text); }
///     finally { target.Exit(); }
///     </code>
///     <para>
///         <c>DispatchProxy</c> from the .NET library does the same with less code here, but it packs the arguments
///         into an array and boxes them on every call. This writes the instructions directly
///         (<c>System.Reflection.Emit</c>), which is about as fast as writing the class by hand.
///     </para>
/// </remarks>
internal static class SingletonProxies
{
    private static readonly ConcurrentDictionary<Type, Func<SingletonSlot, object>> Factories = new();
    private static readonly Lock Gate = new();

    private static readonly ModuleBuilder Module = AssemblyBuilder
        .DefineDynamicAssembly(new AssemblyName("Fluint.SingletonProxies"), AssemblyBuilderAccess.Run)
        .DefineDynamicModule("Fluint.SingletonProxies");

    private static readonly MethodInfo Enter = typeof(SingletonSlot).GetMethod(nameof(SingletonSlot.Enter))!;

    private static readonly MethodInfo Exit =
        typeof(SingletonSlot.Target).GetMethod(nameof(SingletonSlot.Target.Exit))!;

    private static readonly MethodInfo Instance =
        typeof(SingletonSlot.Target).GetProperty(nameof(SingletonSlot.Target.Instance))!.GetMethod!;

    private static readonly MethodInfo TypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!;

    /// <summary>
    ///     Whether an interface can be forwarded. Not when it belongs to a module that can be unloaded (then no
    ///     other module can even name it, so nobody needs a stable object), and not when generated code cannot
    ///     see or implement one of its members.
    /// </summary>
    public static bool Supports(Type abstraction)
    {
        return abstraction is { IsInterface: true, IsVisible: true, IsCollectible: false }
               && MethodsOf(abstraction).All(method => method is { IsPublic: true, IsStatic: false }
                                                       || !method.IsAbstract);
    }

    public static object Create(Type abstraction, SingletonSlot slot)
    {
        if (!Factories.TryGetValue(abstraction, out var factory))
        {
            lock (Gate)
            {
                factory = Factories.GetOrAdd(abstraction, Generate);
            }
        }

        return factory(slot);
    }

    private static Func<SingletonSlot, object> Generate(Type abstraction)
    {
        var type = Module.DefineType($"Forward{Factories.Count}.{abstraction.Name}",
            TypeAttributes.Public | TypeAttributes.Sealed, typeof(object), [abstraction]);

        var slot = type.DefineField("_slot", typeof(SingletonSlot), FieldAttributes.Private | FieldAttributes.InitOnly);
        GenerateConstructor(type, slot);

        var events = new[] { abstraction }.Concat(abstraction.GetInterfaces())
            .SelectMany(declaring => declaring.GetEvents())
            .SelectMany(definition => new[]
            {
                (Accessor: definition.AddMethod, Notify: nameof(SingletonSlot.Subscribed), definition),
                (Accessor: definition.RemoveMethod, Notify: nameof(SingletonSlot.Unsubscribed), definition)
            })
            .Where(entry => entry.Accessor is not null)
            .ToDictionary(entry => entry.Accessor!, entry => (entry.Notify, entry.definition));

        var names = new HashSet<string>();

        foreach (var method in MethodsOf(abstraction).Where(method => method is { IsPublic: true, IsStatic: false, IsVirtual: true }))
        {
            GenerateMethod(type, slot, method, names, events);
        }

        var finished = type.CreateType();
        return instance => Activator.CreateInstance(finished, instance)!;
    }

    private static IEnumerable<MethodInfo> MethodsOf(Type abstraction)
    {
        return new[] { abstraction }.Concat(abstraction.GetInterfaces()).SelectMany(declaring => declaring.GetMethods(
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.DeclaredOnly));
    }

    private static void GenerateConstructor(TypeBuilder type, FieldInfo slot)
    {
        var constructor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard,
            [typeof(SingletonSlot)]);
        var code = constructor.GetILGenerator();
        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Call, typeof(object).GetConstructor([])!);
        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Stfld, slot);
        code.Emit(OpCodes.Ret);
    }

    private static void GenerateMethod(TypeBuilder type, FieldInfo slot, MethodInfo method, HashSet<string> names,
        Dictionary<MethodInfo, (string Notify, EventInfo Event)> events)
    {
        // Two interfaces can declare the same method. Both need an implementation, so the second gets a longer name.
        var name = names.Add(method.ToString()!) ? method.Name : $"{method.DeclaringType!.FullName}.{method.Name}";

        var builder = type.DefineMethod(name,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig |
            MethodAttributes.NewSlot | (method.Attributes & MethodAttributes.SpecialName),
            CallingConventions.HasThis);

        var generics = method.IsGenericMethodDefinition ? CopyGenericParameters(builder, method) : [];
        var parameters = method.GetParameters();
        var returnType = Substitute(method.ReturnType, generics);

        // "Custom modifiers" are how 'in' parameters and 'init' setters are marked. The runtime only accepts the
        // method as an implementation when they match too.
        builder.SetSignature(returnType,
            method.ReturnParameter.GetRequiredCustomModifiers(), method.ReturnParameter.GetOptionalCustomModifiers(),
            parameters.Select(parameter => Substitute(parameter.ParameterType, generics)).ToArray(),
            parameters.Select(parameter => parameter.GetRequiredCustomModifiers()).ToArray(),
            parameters.Select(parameter => parameter.GetOptionalCustomModifiers()).ToArray());

        foreach (var parameter in parameters)
        {
            builder.DefineParameter(parameter.Position + 1, parameter.Attributes & (ParameterAttributes.In | ParameterAttributes.Out), parameter.Name);
        }

        var code = builder.GetILGenerator();
        var target = code.DeclareLocal(typeof(SingletonSlot.Target));
        var result = method.ReturnType == typeof(void) ? null : code.DeclareLocal(returnType);

        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Ldfld, slot);
        code.Emit(OpCodes.Call, Enter);
        code.Emit(OpCodes.Stloc, target);

        code.BeginExceptionBlock();
        code.Emit(OpCodes.Ldloc, target);
        code.Emit(OpCodes.Call, Instance);
        code.Emit(OpCodes.Castclass, method.DeclaringType!);

        for (var index = 1; index <= parameters.Length; index++)
        {
            code.Emit(OpCodes.Ldarg, (short)index);
        }

        code.Emit(OpCodes.Callvirt, generics.Length > 0 ? method.MakeGenericMethod(generics) : method);

        if (result is not null)
        {
            code.Emit(OpCodes.Stloc, result);
        }

        if (events.TryGetValue(method, out var subscription))
        {
            code.Emit(OpCodes.Ldarg_0);
            code.Emit(OpCodes.Ldfld, slot);
            code.Emit(OpCodes.Ldstr, subscription.Event.Name);
            code.Emit(OpCodes.Ldtoken, subscription.Event.DeclaringType!);
            code.Emit(OpCodes.Call, TypeFromHandle);
            code.Emit(OpCodes.Ldarg_1);
            code.Emit(OpCodes.Call, typeof(SingletonSlot).GetMethod(subscription.Notify)!);
        }

        code.BeginFinallyBlock();
        code.Emit(OpCodes.Ldloc, target);
        code.Emit(OpCodes.Call, Exit);
        code.EndExceptionBlock();

        if (result is not null)
        {
            code.Emit(OpCodes.Ldloc, result);
        }

        code.Emit(OpCodes.Ret);
        type.DefineMethodOverride(builder, method);
    }

    private static Type[] CopyGenericParameters(MethodBuilder builder, MethodInfo method)
    {
        var originals = method.GetGenericArguments();
        var copies = builder.DefineGenericParameters(originals.Select(original => original.Name).ToArray());

        for (var index = 0; index < originals.Length; index++)
        {
            copies[index].SetGenericParameterAttributes(originals[index].GenericParameterAttributes);

            var constraints = originals[index].GetGenericParameterConstraints();
            var interfaces = constraints.Where(constraint => constraint.IsInterface)
                .Select(constraint => Substitute(constraint, copies)).ToArray();

            if (constraints.FirstOrDefault(constraint => !constraint.IsInterface) is { } baseType)
            {
                copies[index].SetBaseTypeConstraint(Substitute(baseType, copies));
            }

            copies[index].SetInterfaceConstraints(interfaces);
        }

        return copies;
    }

    /// <summary>Rewrites a type that mentions the interface method's own type parameters to mention the copies.</summary>
    private static Type Substitute(Type type, Type[] generics)
    {
        if (generics.Length == 0 || !type.ContainsGenericParameters)
        {
            return type;
        }

        if (type.IsGenericMethodParameter)
        {
            return generics[type.GenericParameterPosition];
        }

        if (type.HasElementType)
        {
            var element = Substitute(type.GetElementType()!, generics);
            return type.IsByRef ? element.MakeByRefType()
                : type.IsPointer ? element.MakePointerType()
                : type.IsSZArray ? element.MakeArrayType()
                : element.MakeArrayType(type.GetArrayRank());
        }

        return type.IsGenericType
            ? type.GetGenericTypeDefinition()
                .MakeGenericType(type.GetGenericArguments().Select(argument => Substitute(argument, generics)).ToArray())
            : type;
    }
}
