//
// BuiltIn.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Fluint.Browser;

/// <summary>The modules that are part of this program, see <c>Modules.props</c>.</summary>
internal static class BuiltIn
{
    public static IReadOnlyList<Assembly> Modules()
    {
        return
        [
            .. typeof(BuiltIn).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Where(entry => entry.Value == "Module").Select(entry => Assembly.Load(entry.Key))
        ];
    }
}
