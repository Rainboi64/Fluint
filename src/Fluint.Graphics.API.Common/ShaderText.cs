//
// ShaderText.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Shader files are written once, in GLSL, without a <c>#version</c> line. Everything that is spelled
///     differently in OpenGL's GLSL and in the GLSL that is compiled for Vulkan and Metal goes through a macro, and
///     the backend puts its own definitions of those macros in front of the file:
///     <code>
///         UNIFORM_BLOCK(0, MeshConstants) { mat4 model; ... };   // constant buffer in slot 0
///         STRUCTURED_BUFFER(0, u_line_data);                     // array of vec4 in slot 0
///         STRUCTURED_LOAD(u_line_data, i)                        // element i of it
///         TEXTURE_2D(1, u_albedo);                               // texture in slot 1
///         VARYING(0) out vec3 fs_normal;                         // passed from vertex to pixel stage
///         VERTEX_ID                                              // number of the vertex being shaded
///         INSTANCE_ID                                            // which time DrawInstanced is drawing it
///     </code>
///     Two vertex shaders that calculate <c>gl_Position</c> in the same way put a corner at exactly the same place, on every backend. So something can be
///     drawn over what another shader has drawn, with a depth test that lets the same depth pass.
/// </summary>
public static partial class ShaderText
{
    /// <summary>
    ///     OpenGL 3.3 has no syntax for writing a slot number in a shader, so the numbers disappear here and are
    ///     applied after linking; <see cref="FindUniformBlockSlots" /> reads them from the text.
    /// </summary>
    public const string OpenGLPrelude =
        """
        #define UNIFORM_BLOCK(slot, name) layout(std140) uniform name
        #define STRUCTURED_BUFFER(slot, name) uniform samplerBuffer name
        #define STRUCTURED_LOAD(name, index) texelFetch(name, index)
        #define TEXTURE_2D(slot, name) uniform sampler2D name
        #define VARYING(location_)
        #define VERTEX_ID gl_VertexID
        #define INSTANCE_ID gl_InstanceID

        """;

    // Without this a compiler may calculate a place in another order in each shader, and then the last digits differ.
    private const string VertexPrelude = "invariant gl_Position;\n";

    public static string Read(string backendName, string filePath)
    {
        return File.Exists(filePath)
            ? File.ReadAllText(filePath)
            : throw new EngineApiException(backendName, $"shader file not found: {Path.GetFullPath(filePath)}");
    }

    /// <summary>
    ///     Version line, the backend's macro definitions, the caller's macros, then the shader.
    /// </summary>
    public static string Assemble(string versionLine, string prelude, ShaderStage stage, IReadOnlyDictionary<string, string> macros,
        string shaderText)
    {
        var source = new StringBuilder();
        source.Append(versionLine).Append('\n');
        source.Append(prelude);
        if (stage == ShaderStage.Vertex)
        {
            source.Append(VertexPrelude);
        }

        foreach (var (name, value) in macros)
        {
            source.Append("#define ").Append(name).Append(' ').Append(value).Append('\n');
        }

        // Makes the line numbers in compiler messages match the file again.
        source.Append("#line 1\n");

        // The #version line belongs to the backend. Text that brings its own loses it.
        source.Append(VersionLine().Replace(shaderText, string.Empty, 1));
        return source.ToString();
    }

    public static Dictionary<string, int> FindUniformBlockSlots(string shaderText)
    {
        return Find(UniformBlock(), shaderText);
    }

    /// <summary>
    ///     Slots of textures and structured buffers; in OpenGL both are samplers.
    /// </summary>
    public static Dictionary<string, int> FindTextureSlots(string shaderText)
    {
        return Find(TextureDeclaration(), shaderText);
    }

    private static Dictionary<string, int> Find(Regex pattern, string shaderText)
    {
        var slots = new Dictionary<string, int>();
        foreach (Match match in pattern.Matches(shaderText))
        {
            slots[match.Groups[2].Value] = int.Parse(match.Groups[1].Value);
        }

        return slots;
    }

    [GeneratedRegex(@"\A\s*#version[^\n]*\n?")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"\bUNIFORM_BLOCK\s*\(\s*(\d+)\s*,\s*(\w+)\s*\)")]
    private static partial Regex UniformBlock();

    [GeneratedRegex(@"\b(?:STRUCTURED_BUFFER|TEXTURE_2D)\s*\(\s*(\d+)\s*,\s*(\w+)\s*\)")]
    private static partial Regex TextureDeclaration();
}
