//
// ToolGroup.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Input;

namespace Fluint.Layer.Levels.Map;

/// <summary>Tools that belong together. Each of them says which group it is in, see <see cref="IMapTool.Group" />, and all say the same.</summary>
/// <param name="Id">Lowercase and unique.</param>
/// <param name="Title">For the menu.</param>
/// <param name="Shortcut">
///     The key that takes the tool of the group that was used last, at first the one with the smallest <see cref="IMapTool.Order" />. The key binding is called
///     <c>map.tools.</c> and then <paramref name="Id" />. <see cref="Key.Unknown" /> for none.
/// </param>
public sealed record ToolGroup(string Id, string Title, Key Shortcut = Key.Unknown);
