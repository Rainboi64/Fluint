// 
// Draw.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using Assimp;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Debug;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Commands;

namespace Fluint.IO.Base;

// Dangerous: it opens whatever file the caller names.
[Command("draw", "Draws the triangles of a mesh file through the debug renderer, in random colours.",
    Access = CommandAccess.Dangerous)]
public class Draw : Command<Draw.Arguments>
{
    private readonly ModulePacket _packet;

    public Draw(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var server = _packet.GetSingleton<IDebugServer>();
        var context = AssimpNative.CreateContext();
        var scene = context.ImportFile(arguments.Path);
        var random = new Random();
        foreach (var mesh in scene.Meshes)
        {
            var indices = new List<int>();
            var vertices = new List<PositionColorVertex>();
            foreach (var face in mesh.Faces)
            {
                indices.AddRange(face.Indices);
            }

            foreach (var index in indices)
            {
                var vertex = mesh.Vertices[index];
                vertices.Add(new PositionColorVertex(new Vector3(vertex.X, vertex.Y, vertex.Z),
                    (Vector4)random.NextColor()));
            }

            server.DrawVertices(vertices);
        }

        return CommandResult.Ok(new { meshes = scene.Meshes.Count });
    }

    public sealed class Arguments
    {
        [Parameter("The mesh file to draw.", FilePath = true)]
        public required string Path
        {
            get;
            init;
        }
    }
}