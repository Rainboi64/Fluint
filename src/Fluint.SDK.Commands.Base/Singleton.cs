//
// Singleton.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

// Dangerous: it reads any property and calls any method of any singleton by name.
[Command("singleton", "Reads a property or calls a method of a singleton module, by name.",
    Access = CommandAccess.Dangerous)]
public class Singleton : Command<Singleton.Arguments>
{
    public enum Operation
    {
        Field,
        Property,
        Func
    }

    private readonly ModulePacket _packet;

    public Singleton(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var type = _packet.SingletonMappings.Keys.FirstOrDefault(key => key.FullName == arguments.Type);

        if (type is null)
        {
            return CommandResult.Error($"Singleton with name {arguments.Type} not found.");
        }

        var singleton = _packet.SingletonMappings[type];

        if (arguments.Operation != Operation.Func)
        {
            var property = type.GetProperties().FirstOrDefault(info => info.Name == arguments.Member);

            return property is null
                ? CommandResult.Error($"{type.FullName} has no property called '{arguments.Member}'.")
                : Describe(property.GetValue(singleton));
        }

        var method = singleton.GetType()
            .GetMethods()
            .Where(info => info.Name == arguments.Member)
            .FirstOrDefault(info => info.GetParameters().Length == arguments.Parameters.Length);

        if (method is null)
        {
            return CommandResult.Error(
                $"{type.FullName} has no method called '{arguments.Member}' with {arguments.Parameters.Length} parameter(s).");
        }

        return Describe(method.Invoke(singleton, arguments.Parameters.Cast<object>().ToArray()));
    }

    // A simple value travels as it is; anything else is a live object, so only its text leaves here.
    private static CommandResult Describe(object value)
    {
        return value switch
        {
            null => CommandResult.Success,
            string or bool or int or long or float or double => CommandResult.Ok(value, value.ToString()),
            _ => CommandResult.Ok(value.ToString(), value.ToString())
        };
    }

    public sealed class Arguments
    {
        [Parameter("Full name of the singleton's interface, for example Fluint.Layer.Diagnostics.ILogger.")]
        public required string Type
        {
            get;
            init;
        }

        [Parameter("'property' (or 'field') reads a property; 'func' calls a method.")]
        public required Operation Operation
        {
            get;
            init;
        }

        [Parameter("Name of the property or method.")]
        public required string Member
        {
            get;
            init;
        }

        [Parameter("Arguments for the method, when the operation is 'func'.", Rest = true)]
        public string[] Parameters
        {
            get;
            init;
        } = [];
    }
}
