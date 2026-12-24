using System;
using Fluint.Input.Base;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Implementation.Geometry.Tests.Support;

/// <summary>
///     What the input classes ask the module container for, without the rest of the application.
///     This is the only place in the tests that knows how <see cref="ModulePacket" /> is put together.
/// </summary>
public static class TestModules
{
    /// <summary>The real bindings manager, with no bindings and nothing saved in configuration.</summary>
    public static BindingsManager CreateBindings()
    {
        var modules = new ModuleCollection();
        modules.AddInstance<IConfigurationManager>(new EmptyConfiguration());
        return new BindingsManager(modules.GenerateModulePacket(null));
    }

    private sealed class EmptyConfiguration : IConfigurationManager
    {
        public T Get<T>() where T : IConfiguration => throw new InvalidOperationException("Nothing is configured.");

        public void Add(IConfiguration configuration)
        {
        }

        public void Save()
        {
        }

        public bool Contains<T>() where T : IConfiguration => false;
    }
}
