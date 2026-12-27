//
// NotAModuleAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer;

/// <summary>
///     Says that a class implements a module interface only for the code that creates it, for example because it stands
///     in front of the real implementation and changes a few answers. The search for modules leaves it out, so it never
///     answers a request for that interface.
/// </summary>
/// <example>
///     <code>
///     [NotAModule]
///     internal sealed class QuietInput(IInputManager real) : IInputManager { … }
///     </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NotAModuleAttribute : Attribute;
