//
// ILevelOperation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels.Operations;

/// <summary>
///     Something that can be done to a level: create a box, extrude a face. Every class that implements this is
///     found by the module scan and becomes available to the user interface, to commands and to agents at once.
/// </summary>
/// <remarks>
///     <para>Derive from <see cref="LevelOperation{TRequest}" />; it takes care of the request type.</para>
///     <para>
///         <b>Rules.</b> An operation keeps nothing between calls: one object serves every document and every user,
///         and it can be replaced by a newer version at any time. It changes the document only through the
///         <see cref="IEditContext" /> it is given. It either finishes or throws; when it throws, everything it
///         did is taken back. It does not have to think about undo, results, transactions or threads.
///     </para>
/// </remarks>
/// <example>
///     A complete module. Put it in a class library that references only <c>Fluint.Layer</c>, copy the DLL to the
///     <c>base</c> folder, and <c>{"op": "create_pyramid", "min": [0,0,0], "max": [2,3,2]}</c> works.
///     <code>
///     using System.ComponentModel;
///     using Fluint.Layer.Levels;
///     using Fluint.Layer.Levels.Geometry;
///     using Fluint.Layer.Levels.Operations;
///     using Fluint.Layer.Mathematics;
///
///     // The parameters. "required" makes one mandatory; a default value makes it optional.
///     // [Description] is what people and agents read, so give the unit.
///     public sealed record CreatePyramidRequest
///     {
///         [Description("One corner of the base, in metres.")]
///         public required Vector3 Min { get; init; }
///
///         [Description("The opposite corner; its height is the tip's height.")]
///         public required Vector3 Max { get; init; }
///
///         [Description("The new object's name. Chosen automatically when left out.")]
///         public string? Name { get; init; }
///     }
///
///     public sealed class CreatePyramid : LevelOperation&lt;CreatePyramidRequest&gt;
///     {
///         public override string Name => "create_pyramid";
///         public override string Description => "Creates a four-sided pyramid that fills a box.";
///
///         protected override void Execute(CreatePyramidRequest request, IEditContext context)
///         {
///             var box = LevelBounds.FromCorners(context.Snap(request.Min), context.Snap(request.Max));
///             if (box.Size.Y &lt;= 0)
///             {
///                 throw new LevelEditException("invalid_size", "The pyramid has no height.",
///                     "Make max.y larger than min.y.");
///             }
///
///             var builder = new SolidBuilder();
///             var a = builder.AddVertex(new Vector3(box.Min.X, box.Min.Y, box.Max.Z));
///             var b = builder.AddVertex(new Vector3(box.Max.X, box.Min.Y, box.Max.Z));
///             var c = builder.AddVertex(new Vector3(box.Max.X, box.Min.Y, box.Min.Z));
///             var d = builder.AddVertex(new Vector3(box.Min.X, box.Min.Y, box.Min.Z));
///             var tip = builder.AddVertex(new Vector3(box.Center.X, box.Max.Y, box.Center.Z));
///             builder.AddFace(d, c, b, a);      // corners counter-clockwise, seen from outside
///             builder.AddFace(a, b, tip);
///             builder.AddFace(b, c, tip);
///             builder.AddFace(c, d, tip);
///             builder.AddFace(d, a, tip);
///             context.CreateSolid(request.Name, "pyramid", builder.Build());
///         }
///     }
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface ILevelOperation : IModule
{
    /// <summary>What callers write to ask for it: lowercase words joined by underscores, unique.</summary>
    string Name
    {
        get;
    }

    /// <summary>What it does, in a sentence or two, with units and directions.</summary>
    string Description
    {
        get;
    }

    /// <summary>
    ///     Whether it also changes something outside of the level, such as a file of the project. It is never tried out on a copy of the
    ///     level then, see <see cref="LevelDocument.IsCopy" />.
    /// </summary>
    bool ReachesOutside => false;

    /// <summary>The type of its parameters: a class with properties that JSON can fill.</summary>
    Type RequestType
    {
        get;
    }

    /// <summary>Does it. Called by <see cref="ILevelEditor" /> only.</summary>
    void Execute(object request, IEditContext context);
}

/// <summary>The base class to derive operations from. See the example on <see cref="ILevelOperation" />.</summary>
/// <typeparam name="TRequest">
///     The parameters. One request type belongs to one operation: <see cref="ILevelEditor.Execute" /> finds the
///     operation by it.
/// </typeparam>
public abstract class LevelOperation<TRequest> : ILevelOperation where TRequest : class
{
    public abstract string Name
    {
        get;
    }

    public abstract string Description
    {
        get;
    }

    public virtual bool ReachesOutside => false;

    public Type RequestType => typeof(TRequest);

    void ILevelOperation.Execute(object request, IEditContext context)
    {
        Execute((TRequest)request, context);
    }

    protected abstract void Execute(TRequest request, IEditContext context);
}
