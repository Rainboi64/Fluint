//
// AssemblyInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.CompilerServices;
using Fluint.Layer.Modularity;

[assembly: ModuleSwap(SwapLevel.Live)]
[assembly: InternalsVisibleTo("Fluint.Secrets.Tests")]
[assembly: InternalsVisibleTo("Fluint.Chat.Tests")]
