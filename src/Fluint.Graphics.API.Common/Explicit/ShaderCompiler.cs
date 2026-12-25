//
// ShaderCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Silk.NET.Core.Contexts;
using Silk.NET.Shaderc;
using Silk.NET.SPIRV;
using Silk.NET.SPIRV.Cross;
using Compiler = Silk.NET.SPIRV.Cross.Compiler;
using Context = Silk.NET.SPIRV.Cross.Context;
using ResourceType = Silk.NET.SPIRV.Cross.ResourceType;

namespace Fluint.Graphics.API.Common.Explicit;

public enum BindingKind
{
    ConstantBuffer,
    StructuredBuffer,
    Texture
}

/// <summary>
///     Something a shader reads, by the slot number written in the shader.
/// </summary>
public readonly record struct ShaderBinding(BindingKind Kind, string Name, int Slot, int SizeInBytes)
{
    // A shader numbers constant buffers, structured buffers and textures separately, each from 0. Vulkan has one
    // number line for all of them, so each kind gets its own stretch of it. Metal keeps textures apart but puts
    // both kinds of buffers on one line, so the same offsets serve there.
    public const int StructuredBufferOffset = CommandRecorder.MaxConstantBufferSlots;
    public const int TextureOffset = StructuredBufferOffset + CommandRecorder.MaxTextureSlots;

    /// <summary>
    ///     The <c>binding</c> number in SPIR-V.
    /// </summary>
    public int Binding => Kind switch
    {
        BindingKind.ConstantBuffer => Slot,
        BindingKind.StructuredBuffer => StructuredBufferOffset + Slot,
        _ => TextureOffset + Slot
    };
}

/// <summary>
///     A value passed from the vertex to the pixel stage.
/// </summary>
public readonly record struct StageVariable(string Name, int Location, string Type);

/// <param name="SpirV">The compiled shader, the format Vulkan takes.</param>
/// <param name="Bindings">Everything the shader reads.</param>
/// <param name="Inputs">What the stage receives. For a vertex shader these are the vertex attributes.</param>
/// <param name="Outputs">What the stage hands on.</param>
public sealed record CompiledShader(
    byte[] SpirV,
    IReadOnlyList<ShaderBinding> Bindings,
    IReadOnlyList<StageVariable> Inputs,
    IReadOnlyList<StageVariable> Outputs);

/// <summary>
///     Turns the GLSL files into what Vulkan and Metal understand. Shaderc compiles GLSL to SPIR-V, a compact
///     instruction format; SPIRV-Cross reads SPIR-V and can say what the shader uses (reflection) or write it out
///     again in another language, here Metal's.
/// </summary>
public static unsafe class ShaderCompiler
{
    private const string VersionLine = "#version 450 core";

    // {0} and {1} are the offsets from ShaderBinding.
    private static readonly string Prelude =
        $"""
         #define UNIFORM_BLOCK(slot, name) layout(std140, set = 0, binding = slot) uniform name
         #define STRUCTURED_BUFFER(slot, name) layout(std430, set = 0, binding = {ShaderBinding.StructuredBufferOffset} + slot) readonly buffer name##_block {CurlyOpen} vec4 name[]; {CurlyClose}
         #define STRUCTURED_LOAD(name, index) name[index]
         #define TEXTURE_2D(slot, name) layout(set = 0, binding = {ShaderBinding.TextureOffset} + slot) uniform sampler2D name
         #define VARYING(location_) layout(location = location_)
         #define VERTEX_ID gl_VertexIndex
         #define INSTANCE_ID gl_InstanceIndex

         """;

    private const string CurlyOpen = "{";
    private const string CurlyClose = "}";

    private static readonly Lazy<Shaderc> ShadercApi = new(() => new Shaderc(Load("shaderc_shared")));
    private static readonly Lazy<Cross> CrossApi = new(() => new Cross(Load("spirv-cross")));

    public static CompiledShader Compile(string backendName, string shaderName, ShaderStage stage, string shaderText,
        IReadOnlyDictionary<string, string> macros)
    {
        var source = ShaderText.Assemble(VersionLine, Prelude, stage, macros, shaderText);
        var spirV = CompileToSpirV(backendName, shaderName, stage, source);
        return Reflect(backendName, shaderName, spirV);
    }

    private static byte[] CompileToSpirV(string backendName, string shaderName, ShaderStage stage, string source)
    {
        var api = ShadercApi.Value;
        var compiler = api.CompilerInitialize();
        var options = api.CompileOptionsInitialize();

        try
        {
            api.CompileOptionsSetTargetEnv(options, TargetEnv.Vulkan, (uint)EnvVersion.Vulkan11);

            // Unoptimised SPIR-V keeps blocks and variables the shader declares but does not use, so what
            // reflection reports is what the source says. The driver optimises when it builds the pipeline.
            api.CompileOptionsSetOptimizationLevel(options, OptimizationLevel.Zero);

            var kind = stage switch
            {
                ShaderStage.Vertex => ShaderKind.VertexShader,
                ShaderStage.Pixel => ShaderKind.FragmentShader,
                _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Only vertex and pixel shaders.")
            };

            var text = Encoding.UTF8.GetBytes(source);
            var name = Encoding.UTF8.GetBytes(shaderName + '\0');
            var entry = "main\0"u8;

            fixed (byte* textPointer = text)
            fixed (byte* namePointer = name)
            fixed (byte* entryPointer = entry)
            {
                var result = api.CompileIntoSpv(compiler, textPointer, (nuint)text.Length, kind, namePointer,
                    entryPointer, options);

                try
                {
                    if (api.ResultGetCompilationStatus(result) != CompilationStatus.Success)
                    {
                        var log = Marshal.PtrToStringUTF8((nint)api.ResultGetErrorMessage(result));
                        throw new EngineApiException(backendName, $"{shaderName} failed to compile:\n{log}");
                    }

                    return new ReadOnlySpan<byte>(api.ResultGetBytes(result), (int)api.ResultGetLength(result))
                        .ToArray();
                }
                finally
                {
                    api.ResultRelease(result);
                }
            }
        }
        finally
        {
            api.CompileOptionsRelease(options);
            api.CompilerRelease(compiler);
        }
    }

    private static CompiledShader Reflect(string backendName, string shaderName, byte[] spirV)
    {
        return WithCompiler(backendName, shaderName, spirV, Backend.None, (cross, compiler) =>
        {
            var bindings = new List<ShaderBinding>();

            foreach (var resource in Resources(cross, (Compiler*)compiler, ResourceType.UniformBuffer))
            {
                nuint size = 0;
                var type = cross.CompilerGetTypeHandle((Compiler*)compiler, resource.BaseTypeId);
                cross.CompilerGetDeclaredStructSize((Compiler*)compiler, type, &size);

                bindings.Add(new ShaderBinding(BindingKind.ConstantBuffer, Text(resource.Name),
                    Decoration(cross, compiler, resource.Id, Silk.NET.SPIRV.Decoration.Binding), (int)size));
            }

            foreach (var resource in Resources(cross, (Compiler*)compiler, ResourceType.StorageBuffer))
            {
                bindings.Add(new ShaderBinding(BindingKind.StructuredBuffer, Text(resource.Name),
                    Decoration(cross, compiler, resource.Id, Silk.NET.SPIRV.Decoration.Binding) -
                    ShaderBinding.StructuredBufferOffset, 0));
            }

            foreach (var resource in Resources(cross, (Compiler*)compiler, ResourceType.SampledImage))
            {
                bindings.Add(new ShaderBinding(BindingKind.Texture, Text(resource.Name),
                    Decoration(cross, compiler, resource.Id, Silk.NET.SPIRV.Decoration.Binding) -
                    ShaderBinding.TextureOffset, 0));
            }

            return new CompiledShader(spirV, bindings,
                Variables(cross, compiler, ResourceType.StageInput),
                Variables(cross, compiler, ResourceType.StageOutput));
        });
    }

    /// <summary>
    ///     Writes a compiled shader out as Metal source. Its entry point is called <c>main0</c>; constant buffers,
    ///     structured buffers and textures land on the indices <see cref="ShaderBinding" /> describes.
    /// </summary>
    public static string ToMetal(string backendName, string shaderName, ShaderStage stage, CompiledShader shader)
    {
        return WithCompiler(backendName, shaderName, shader.SpirV, Backend.Msl, (cross, handle) =>
        {
            var compiler = (Compiler*)handle;

            CompilerOptions* options;
            cross.CompilerCreateCompilerOptions(compiler, &options);

            // 2.3 is the first version available on every Apple Silicon Mac.
            cross.CompilerOptionsSetUint(options, CompilerOption.MslVersion, 20300);
            cross.CompilerInstallCompilerOptions(compiler, options);

            foreach (var binding in shader.Bindings)
            {
                var target = new MslResourceBinding
                {
                    Stage = stage == ShaderStage.Vertex ? ExecutionModel.Vertex : ExecutionModel.Fragment,
                    DescSet = 0,
                    Binding = (uint)binding.Binding,
                    MslBuffer = (uint)binding.Binding,
                    MslTexture = (uint)binding.Slot,
                    MslSampler = (uint)binding.Slot
                };

                cross.CompilerMslAddResourceBinding(compiler, &target);
            }

            byte* source;
            if (cross.CompilerCompile(compiler, &source) != Result.Success)
            {
                throw new EngineApiException(backendName, $"{shaderName} could not be translated to Metal");
            }

            return Text(source);
        });
    }

    /// <summary>
    ///     Checks that the pixel stage receives exactly what the vertex stage sends. OpenGL does this when it links
    ///     a program; Vulkan leaves it to the application and draws garbage.
    /// </summary>
    public static void CheckInterface(string backendName, string vertexName, CompiledShader vertex, string pixelName,
        CompiledShader pixel)
    {
        foreach (var input in pixel.Inputs)
        {
            StageVariable? match = null;
            foreach (var output in vertex.Outputs)
            {
                if (output.Location == input.Location)
                {
                    match = output;
                }
            }

            if (match == null)
            {
                throw new EngineApiException(backendName,
                    $"{pixelName} reads '{input.Name}' at location {input.Location}, which {vertexName} does not write");
            }

            if (match.Value.Type != input.Type)
            {
                throw new EngineApiException(backendName,
                    $"{pixelName} reads '{input.Name}' as {input.Type}, but {vertexName} writes {match.Value.Type} at location {input.Location}");
            }
        }
    }

    private delegate T CompilerAction<out T>(Cross cross, nint compiler);

    private static T WithCompiler<T>(string backendName, string shaderName, byte[] spirV, Backend backend,
        CompilerAction<T> action)
    {
        var cross = CrossApi.Value;
        Context* context;

        if (cross.ContextCreate(&context) != Result.Success)
        {
            throw new EngineApiException(backendName, "SPIRV-Cross could not start");
        }

        try
        {
            fixed (byte* words = spirV)
            {
                ParsedIr* parsed;
                Compiler* compiler;

                if (cross.ContextParseSpirv(context, (uint*)words, (nuint)(spirV.Length / 4), &parsed) !=
                    Result.Success ||
                    cross.ContextCreateCompiler(context, backend, parsed, CaptureMode.TakeOwnership, &compiler) !=
                    Result.Success)
                {
                    throw new EngineApiException(backendName,
                        $"{shaderName}: {Text(cross.ContextGetLastErrorString(context))}");
                }

                return action(cross, (nint)compiler);
            }
        }
        finally
        {
            // Everything SPIRV-Cross handed out belongs to the context and goes with it.
            cross.ContextDestroy(context);
        }
    }

    private static ReadOnlySpan<ReflectedResource> Resources(Cross cross, Compiler* compiler, ResourceType type)
    {
        Resources* resources;
        ReflectedResource* list;
        nuint count;

        cross.CompilerCreateShaderResources(compiler, &resources);
        cross.ResourcesGetResourceListForType(resources, type, &list, &count);
        return new ReadOnlySpan<ReflectedResource>(list, (int)count);
    }

    private static List<StageVariable> Variables(Cross cross, nint compiler, ResourceType type)
    {
        var variables = new List<StageVariable>();

        foreach (var resource in Resources(cross, (Compiler*)compiler, type))
        {
            var handle = cross.CompilerGetTypeHandle((Compiler*)compiler, resource.TypeId);
            var baseType = cross.TypeGetBasetype(handle) switch
            {
                Basetype.FP32 => "float",
                Basetype.Int32 => "int",
                Basetype.Uint32 => "uint",
                var other => other.ToString()
            };

            var size = cross.TypeGetVectorSize(handle);
            variables.Add(new StageVariable(Text(resource.Name),
                Decoration(cross, compiler, resource.Id, Silk.NET.SPIRV.Decoration.Location),
                size == 1 ? baseType : baseType + size));
        }

        return variables;
    }

    private static int Decoration(Cross cross, nint compiler, uint id, Decoration decoration)
    {
        return (int)cross.CompilerGetDecoration((Compiler*)compiler, id, decoration);
    }

    private static string Text(byte* text)
    {
        return Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;
    }

    private static INativeContext Load(string name)
    {
        var fileName = NativeLibraries.FileName(name);
        return new DefaultNativeContext(NativeLibraries.Find(fileName) ?? fileName);
    }
}

/// <summary>
///     A shader stage for backends that compile through SPIR-V.
/// </summary>
public abstract class ExplicitShader : Shader
{
    private readonly GraphicsDeviceBase _device;

    protected ExplicitShader(GraphicsDeviceBase device)
    {
        _device = device;
    }

    public string Name
    {
        get;
        private set;
    } = "<inline shader>";

    public CompiledShader Compiled
    {
        get;
        private set;
    }

    protected override void CompileFileInternal(ShaderStage shaderStage, string filePath, VertexType vertexType)
    {
        Name = System.IO.Path.GetFileName(filePath);
        CompileStringInternal(shaderStage, ShaderText.Read(_device.BackendName, filePath), vertexType);
    }

    protected override void CompileStringInternal(ShaderStage shaderStage, string shaderText, VertexType vertexType)
    {
        Compiled = ShaderCompiler.Compile(_device.BackendName, Name, shaderStage, shaderText, Macros);
        CreateModule(shaderStage);

        if (shaderStage == ShaderStage.Vertex)
        {
            InputLayout = new ExplicitInputLayout(VertexLayouts.For(vertexType));
        }
    }

    /// <summary>
    ///     Hands <see cref="Compiled" /> to the graphics API.
    /// </summary>
    protected abstract void CreateModule(ShaderStage stage);
}

/// <summary>
///     A vertex layout as plain data; it becomes part of each native pipeline.
/// </summary>
public sealed class ExplicitInputLayout : IInputLayout
{
    public ExplicitInputLayout(IReadOnlyList<VertexElement> elements)
    {
        Elements = elements;
    }

    public IReadOnlyList<VertexElement> Elements
    {
        get;
    }

    public void Dispose()
    {
    }
}
