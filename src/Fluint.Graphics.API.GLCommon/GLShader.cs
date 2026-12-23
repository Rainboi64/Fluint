//
// GLShader.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     One compiled GLSL stage. The stage cannot draw by itself; <see cref="GLPipeline" /> links a vertex and a
///     pixel stage into a program.
///     <para>
///         Shader files are written without a <c>#version</c> line and declare their resources through three
///         macros, so the same file compiles on every OpenGL backend and states its binding slots in one place:
///     </para>
///     <code>
///         UNIFORM_BLOCK(0, MeshConstants) { mat4 model; ... };   // constant buffer in slot 0
///         STRUCTURED_BUFFER(0, u_line_data);                     // structured buffer in slot 0
///         TEXTURE_2D(1, u_albedo);                               // texture in slot 1
///     </code>
///     <para>
///         OpenGL 3.3 has no syntax for writing a slot number in the shader, so the macros expand to plain
///         declarations and this class reads the slot numbers out of the text. The pipeline applies them after
///         linking.
///     </para>
/// </summary>
public sealed partial class GLShader : Shader
{
    private const string Prelude =
        """
        #define UNIFORM_BLOCK(slot, name) layout(std140) uniform name
        #define STRUCTURED_BUFFER(slot, name) uniform samplerBuffer name
        #define TEXTURE_2D(slot, name) uniform sampler2D name

        """;

    private readonly GLDevice _device;
    private readonly Dictionary<string, int> _textureSlots = [];
    private readonly Dictionary<string, int> _uniformBlockSlots = [];
    private ShaderObject _object;

    public GLShader(GLDevice device)
    {
        _device = device;
    }

    /// <summary>
    ///     File name or other label used in error messages.
    /// </summary>
    public string Name
    {
        get;
        set;
    } = "<inline shader>";

    /// <summary>
    ///     The OpenGL shader name.
    /// </summary>
    public int Handle => _object?.Handle ?? 0;

    /// <summary>
    ///     Uniform block name to constant buffer slot, as declared with <c>UNIFORM_BLOCK</c>.
    /// </summary>
    public IReadOnlyDictionary<string, int> UniformBlockSlots => _uniformBlockSlots;

    /// <summary>
    ///     Sampler name to texture slot, as declared with <c>TEXTURE_2D</c> or <c>STRUCTURED_BUFFER</c>.
    /// </summary>
    public IReadOnlyDictionary<string, int> TextureSlots => _textureSlots;

    public override void Dispose()
    {
        _object?.Dispose();
        InputLayout?.Dispose();
    }

    protected override void CompileFileInternal(ShaderStage shaderStage, string filePath, VertexType vertexType)
    {
        if (!File.Exists(filePath))
        {
            throw new EngineApiException(_device.BackendName, $"shader file not found: {Path.GetFullPath(filePath)}");
        }

        Name = Path.GetFileName(filePath);
        CompileStringInternal(shaderStage, File.ReadAllText(filePath), vertexType);
    }

    protected override void CompileStringInternal(ShaderStage shaderStage, string shaderText, VertexType vertexType)
    {
        // The #version line belongs to the backend. Text that brings its own loses it.
        shaderText = VersionLine().Replace(shaderText, string.Empty, 1);

        foreach (Match match in UniformBlock().Matches(shaderText))
        {
            _uniformBlockSlots[match.Groups[2].Value] = int.Parse(match.Groups[1].Value);
        }

        foreach (Match match in TextureDeclaration().Matches(shaderText))
        {
            _textureSlots[match.Groups[2].Value] = int.Parse(match.Groups[1].Value);
        }

        var source = new StringBuilder();
        source.Append(_device.GlslVersionDirective).Append('\n');
        source.Append(Prelude);

        foreach (var (name, value) in Macros)
        {
            source.Append("#define ").Append(name).Append(' ').Append(value).Append('\n');
        }

        // Makes the line numbers in compiler messages match the file again.
        source.Append("#line 1\n");
        source.Append(shaderText);

        var handle = GL.CreateShader(shaderStage.ToOpenTK());
        GL.ShaderSource(handle, source.ToString());
        GL.CompileShader(handle);

        GL.GetShader(handle, ShaderParameter.CompileStatus, out var compiled);
        if (compiled == 0)
        {
            var log = GL.GetShaderInfoLog(handle);
            GL.DeleteShader(handle);
            _device.Logger?.Error("[{0}] {1} failed to compile: {2}", _device.BackendName, Name, log);
            throw new EngineApiException(_device.BackendName, $"{Name} failed to compile:\n{log}");
        }

        _device.Label(ObjectLabelIdentifier.Shader, handle, Name);
        _object = new ShaderObject(_device, handle);

        if (shaderStage == ShaderStage.Vertex)
        {
            InputLayout = GLInputLayout.Create(_device, vertexType);
        }
    }

    [GeneratedRegex(@"\A\s*#version[^\n]*\n?")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"\bUNIFORM_BLOCK\s*\(\s*(\d+)\s*,\s*(\w+)\s*\)")]
    private static partial Regex UniformBlock();

    [GeneratedRegex(@"\b(?:STRUCTURED_BUFFER|TEXTURE_2D)\s*\(\s*(\d+)\s*,\s*(\w+)\s*\)")]
    private static partial Regex TextureDeclaration();

    private sealed class ShaderObject : GLResource
    {
        public ShaderObject(GLDevice device, int handle) : base(device)
        {
            Handle = handle;
        }

        public int Handle
        {
            get;
        }

        protected override void Release()
        {
            GL.DeleteShader(Handle);
        }
    }
}
