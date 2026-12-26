//
// ILevelExport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Layer.Levels;

/// <summary>
///     Turns a document into files for other programs, using the <see cref="ILevelExporter" /> for the format asked
///     for. It returns the files' contents and writes nothing itself.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelExport : IModule
{
    /// <summary>The formats available now, sorted.</summary>
    IReadOnlyList<LevelExportFormat> GetFormats();

    /// <param name="document">What to export.</param>
    /// <param name="format">One of <see cref="GetFormats" />, for example <c>glb</c>.</param>
    /// <param name="options">Null means the defaults.</param>
    /// <exception cref="LevelEditException">There is no such format, or the level cannot be expressed in it.</exception>
    LevelExportResult Export(LevelDocument document, string format, LevelExportOptions? options = null);

    /// <summary>The same in small pieces, for <see cref="IBackground" />. The files are the same to the last bit.</summary>
    /// <param name="document">A <see cref="LevelDocument.CopyToRead" />, because it is read until the last piece is done.</param>
    /// <param name="format">As in <see cref="Export" />.</param>
    /// <param name="options">Null means the defaults.</param>
    /// <exception cref="LevelEditException">There is no such format. What cannot be expressed in it comes out with one of the pieces.</exception>
    Steps<LevelExportResult> Begin(LevelDocument document, string format, LevelExportOptions? options = null);

    /// <summary>The level in the neutral form that exporters receive.</summary>
    ExportScene BuildScene(LevelDocument document, LevelExportOptions? options = null);
}

/// <summary>A format that can be exported to.</summary>
/// <param name="Name">What callers write, which is also the file ending without its dot.</param>
/// <param name="Description">What it is good for.</param>
public sealed record LevelExportFormat(string Name, string Description);

/// <param name="Name">The file name without folder and ending.</param>
/// <param name="IncludeHidden">Also export hidden objects.</param>
/// <param name="Triangulate">
///     Cut every face into triangles. Otherwise a face stays one face, bent or not and with any number of corners, in
///     formats that can hold it.
/// </param>
public sealed record LevelExportOptions(string Name = "level", bool IncludeHidden = false, bool Triangulate = false);

/// <summary>Finished files.</summary>
/// <param name="Files">The main file first. Names have no folder.</param>
/// <param name="Warnings">What the format could not hold.</param>
public sealed record LevelExportResult(IReadOnlyList<LevelExportFile> Files, IReadOnlyList<string> Warnings);

public sealed record LevelExportFile(string Name, byte[] Content);

/// <summary>
///     Writes one file format. Every class that implements this is found by the module scan and can be used at once.
/// </summary>
/// <remarks>
///     An exporter does not see the document. It gets an <see cref="ExportScene" />, where the hard parts are done:
///     polygons are cut into triangles, texture coordinates and normals are calculated, hidden objects are left
///     out. It keeps nothing between calls and does not touch the disk.
/// </remarks>
/// <example>
///     A complete module: a list of spawn points as text. It works as soon as its DLL is in the <c>base</c> folder.
///     <code>
///     using System.Linq;
///     using System.Text;
///     using Fluint.Layer.Levels;
///
///     public sealed class SpawnListExporter : ILevelExporter
///     {
///         public LevelExportFormat Format => new("spawns", "One line per player_start: name x y z, in metres.");
///
///         public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
///         {
///             var lines = from node in scene.Nodes
///                 where node.EntityClass == "player_start"
///                 let p = node.Pose.Position
///                 select System.FormattableString.Invariant($"{node.Name} {p.X} {p.Y} {p.Z}\n");
///             var text = Encoding.UTF8.GetBytes(string.Concat(lines));
///             return new LevelExportResult([new LevelExportFile(options.Name + ".spawns", text)], []);
///         }
///     }
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface ILevelExporter : IModule
{
    LevelExportFormat Format
    {
        get;
    }

    /// <summary>Writes the scene. See the example on <see cref="ILevelExporter" />.</summary>
    /// <exception cref="LevelEditException">The scene cannot be expressed in this format.</exception>
    LevelExportResult Export(ExportScene scene, LevelExportOptions options);
}

/// <summary>A level ready for writing to a file. Axes and unit are those of <see cref="LevelDirection" />.</summary>
/// <param name="Nodes">
///     Every group, solid and entity; a group comes before its members. A copy of a prefab is a node like a group, with a pose
///     of its own, and what is in the prefab follows as its members.
/// </param>
/// <param name="Materials">The names of all materials in use, sorted.</param>
public sealed record ExportScene(IReadOnlyList<ExportNode> Nodes, IReadOnlyList<string> Materials)
{
    /// <summary>
    ///     The colour of every material in <see cref="Materials" />, for formats that can hold one. With an image it is what the
    ///     image is multiplied with, so it is white when nobody chose a colour.
    /// </summary>
    public IReadOnlyDictionary<string, MaterialColor> Colors
    {
        get;
        init;
    } = new Dictionary<string, MaterialColor>();

    /// <summary>
    ///     The images of those that have one, by the name of the material. Materials that show the same picture have the same object
    ///     here, so it has to be written only once.
    /// </summary>
    public IReadOnlyDictionary<string, ExportImage> Images
    {
        get;
        init;
    } = new Dictionary<string, ExportImage>();

    /// <summary>The pictures of bumps of those that have one, like <see cref="Images" />.</summary>
    public IReadOnlyDictionary<string, ExportImage> Normals
    {
        get;
        init;
    } = new Dictionary<string, ExportImage>();

    /// <summary>
    ///     Pictures of how rough and metallic those are where that is not the same everywhere, like <see cref="Images" />: green is the
    ///     roughness and blue the metalness. <see cref="Surfaces" /> has what they are on average.
    /// </summary>
    public IReadOnlyDictionary<string, ExportImage> Reflections
    {
        get;
        init;
    } = new Dictionary<string, ExportImage>();

    /// <summary>What is only nearly right in this scene, in sentences for whoever exports it.</summary>
    public IReadOnlyList<string> Notes
    {
        get;
        init;
    } = [];

    /// <summary>How rough, metallic, glowing and see-through those are that have a file. The others have the defaults.</summary>
    public IReadOnlyDictionary<string, MaterialSurface> Surfaces
    {
        get;
        init;
    } = new Dictionary<string, MaterialSurface>();

    /// <summary>The parts of those that have a file, as they are written there, for formats that can hold data of the application.</summary>
    public IReadOnlyDictionary<string, PropertyMap> Parts
    {
        get;
        init;
    } = new Dictionary<string, PropertyMap>();
}

/// <summary>A picture that goes with an exported level.</summary>
/// <param name="Name">
///     A file name with its ending, <c>.png</c> or <c>.jpg</c>: letters, digits, - and _ only, and not the same for any two. For a
///     file beside the exported one put the name of that in front, because several exports share a folder.
/// </param>
/// <param name="Content">The finished file.</param>
public sealed record ExportImage(string Name, byte[] Content);

/// <summary>One object of an exported level.</summary>
public sealed record ExportNode
{
    public required StableId Id
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    /// <summary>The position of the group or copy it is in in <see cref="ExportScene.Nodes" />, or -1.</summary>
    public required int Parent
    {
        get;
        init;
    }

    public required LevelObjectKind Kind
    {
        get;
        init;
    }

    /// <summary>Where it is, in world space. Groups have none: theirs is always the identity.</summary>
    public required Pose Pose
    {
        get;
        init;
    }

    /// <summary>
    ///     Where it is relative to the node it is in, when that is a copy of a prefab or a living object. Null for all others: the
    ///     pose of a group is always the identity.
    /// </summary>
    public Pose? Local
    {
        get;
        init;
    }

    /// <summary>For a copy: the file of the prefab.</summary>
    public string? Prefab
    {
        get;
        init;
    }

    public string? Layer
    {
        get;
        init;
    }

    public string? EntityClass
    {
        get;
        init;
    }

    public PropertyMap Properties
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>
    ///     The surface of a solid, relative to <see cref="Pose" />. Null for other objects. Copies of a
    ///     prefab in the same size have the same object here, so a format that can use a mesh several times has to write it only once.
    /// </summary>
    public ExportMesh? Mesh
    {
        get;
        init;
    }
}

/// <summary>The faces of a solid.</summary>
/// <param name="Polygons">In face id order.</param>
/// <param name="IsConvex">For formats that store solids as sets of planes.</param>
public sealed record ExportMesh(IReadOnlyList<ExportPolygon> Polygons, bool IsConvex);

/// <summary>One face.</summary>
/// <param name="Material">The material's name; empty when none was chosen.</param>
/// <param name="Normal">The direction it looks in, length 1.</param>
/// <param name="Corners">Counter-clockwise seen from the front.</param>
/// <param name="Triangles">Three positions in <paramref name="Corners" /> per triangle, counter-clockwise.</param>
/// <param name="HasHoles">
///     Whether <paramref name="Corners" /> walks to a hole and back, as in a wall around a doorway. Most formats have no
///     way to say that, and programs that read such an outline draw it wrongly: write the triangles instead.
/// </param>
public sealed record ExportPolygon(string Material, Vector3 Normal, ImmutableArray<ExportCorner> Corners,
    ImmutableArray<int> Triangles, bool HasHoles);

/// <summary>A corner of a face.</summary>
/// <param name="Position">Relative to the node's pose.</param>
/// <param name="Uv">The texture coordinate, v growing upwards. From 0 to 1 is the image once, or a metre when there is none.</param>
/// <param name="Normal">Where the surface looks there, length 1, when the face is a part of something round. Otherwise null, and the normal of the face counts.</param>
public readonly record struct ExportCorner(Vector3 Position, Vector2 Uv, Vector3? Normal = null);
