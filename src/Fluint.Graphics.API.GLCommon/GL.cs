//
// GL.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Diagnostics;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     The functions of OpenGL that Fluint uses, for every kind of OpenGL. They are looked up by name, so it does not matter whether a
///     driver of the desktop has them or a page.
/// </summary>
/// <remarks>
///     The constants are those of OpenTK. Its functions are not used, because their class cannot start in a page: it hands out a function
///     of .NET to native code, and there that has to be known when the program is built. Whoever adds a function here adds its shape to
///     <c>WebGLShapes</c> as well, if no other has the same.
/// </remarks>
public static unsafe class GL
{
    private static delegate* unmanaged<int, void>
        _activeTexture, _bindVertexArray, _clear, _clearStencil, _compileShader, _cullFace, _deleteProgram, _deleteShader, _depthFunc, _disable,
        _enable, _enableVertexAttribArray, _frontFace, _generateMipmap, _linkProgram, _readBuffer, _stencilMask, _useProgram, _drawBuffer;
    private static delegate* unmanaged<int, int, void>
        _attachShader, _bindBuffer, _bindFramebuffer, _bindRenderbuffer, _bindSampler, _bindTexture, _blendEquationSeparate, _detachShader,
        _pixelStorei, _uniform1i, _polygonMode;
    private static delegate* unmanaged<int, int, int, void>
        _bindBufferBase, _drawArrays, _samplerParameteri, _texParameteri, _uniformBlockBinding, _texBuffer;
    private static delegate* unmanaged<int, int, int, int, void>
        _blendFuncSeparate, _drawArraysInstanced, _framebufferRenderbuffer, _renderbufferStorage, _scissor, _viewport;
    private static delegate* unmanaged<int, nint, nint, int, void> _bufferData;
    private static delegate* unmanaged<int, nint, nint, nint, void> _bufferSubData;
    private static delegate* unmanaged<int, int> _checkFramebufferStatus, _createShader;
    private static delegate* unmanaged<float, float, float, float, void> _clearColor;
    private static delegate* unmanaged<byte, byte, byte, byte, void> _colorMask;
    private static delegate* unmanaged<int> _createProgram, _getError;
    private static delegate* unmanaged<byte, void> _depthMask;
    private static delegate* unmanaged<int, int, int, nint, void> _drawElements;
    private static delegate* unmanaged<int, int, int, int, int, void> _framebufferTexture2D, _renderbufferStorageMultisample;
    private static delegate* unmanaged<int, int, int, int, int, int, int, int, int, int, void> _blitFramebuffer;
    private static delegate* unmanaged<float, float, void> _polygonOffset;
    private static delegate* unmanaged<int, int, float, void> _samplerParameterf;
    private static delegate* unmanaged<int, int, int, int, int, int, int, int, nint, void> _texImage2D, _texSubImage2D;
    private static delegate* unmanaged<int, int, int, byte, int, nint, void> _vertexAttribPointer;
    private static delegate* unmanaged<double, void> _clearDepth;
    private static delegate* unmanaged<float, void> _clearDepthf;
    private static delegate* unmanaged<int, int, int, nint, int, void> _drawElementsBaseVertex;
    private static delegate* unmanaged<int, int, byte*, void> _bindAttribLocation;
    private static delegate* unmanaged<int, int, float*, void> _clearBufferfv;
    private static delegate* unmanaged<nint, nint, void> _debugMessageCallback;
    private static delegate* unmanaged<int, int*, void>
        _deleteBuffers, _deleteFramebuffers, _deleteRenderbuffers, _deleteSamplers, _deleteTextures, _deleteVertexArrays, _drawBuffers, _genBuffers,
        _genFramebuffers, _genRenderbuffers, _genSamplers, _genTextures, _genVertexArrays, _getIntegerv;
    private static delegate* unmanaged<int, int, int, int*, byte*, void> _getActiveUniformBlockName;
    private static delegate* unmanaged<int, int, int, int*, void> _getActiveUniformBlockiv;
    private static delegate* unmanaged<int, int, int*, byte*, void> _getProgramInfoLog, _getShaderInfoLog;
    private static delegate* unmanaged<int, int, int*, void> _getProgramiv, _getShaderiv;
    private static delegate* unmanaged<int, byte*> _getString;
    private static delegate* unmanaged<int, int, byte*> _getStringi;
    private static delegate* unmanaged<int, int, int, int, byte*, void> _getTexImage;
    private static delegate* unmanaged<int, byte*, int> _getUniformLocation;
    private static delegate* unmanaged<int, int, int, int, int, int, byte*, void> _readPixels;
    private static delegate* unmanaged<int, int, byte**, int*, void> _shaderSource;

    /// <summary>
    ///     Looks up all functions. Call it when there is a context, before anything else.
    /// </summary>
    /// <param name="find">Gives the address of a function, or 0 when there is none with this name.</param>
    /// <exception cref="EngineApiException">Some that every kind of OpenGL has are missing.</exception>
    public static void Load(Func<string, nint> find)
    {
        var missing = new List<string>();
        _activeTexture = (delegate* unmanaged<int, void>)Find("glActiveTexture");
        _attachShader = (delegate* unmanaged<int, int, void>)Find("glAttachShader");
        _bindBuffer = (delegate* unmanaged<int, int, void>)Find("glBindBuffer");
        _bindBufferBase = (delegate* unmanaged<int, int, int, void>)Find("glBindBufferBase");
        _bindFramebuffer = (delegate* unmanaged<int, int, void>)Find("glBindFramebuffer");
        _bindRenderbuffer = (delegate* unmanaged<int, int, void>)Find("glBindRenderbuffer");
        _bindSampler = (delegate* unmanaged<int, int, void>)Find("glBindSampler");
        _bindTexture = (delegate* unmanaged<int, int, void>)Find("glBindTexture");
        _bindVertexArray = (delegate* unmanaged<int, void>)Find("glBindVertexArray");
        _blendEquationSeparate = (delegate* unmanaged<int, int, void>)Find("glBlendEquationSeparate");
        _blendFuncSeparate = (delegate* unmanaged<int, int, int, int, void>)Find("glBlendFuncSeparate");
        _blitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, int, int, void>)Find("glBlitFramebuffer");
        _bufferData = (delegate* unmanaged<int, nint, nint, int, void>)Find("glBufferData");
        _bufferSubData = (delegate* unmanaged<int, nint, nint, nint, void>)Find("glBufferSubData");
        _checkFramebufferStatus = (delegate* unmanaged<int, int>)Find("glCheckFramebufferStatus");
        _clear = (delegate* unmanaged<int, void>)Find("glClear");
        _clearColor = (delegate* unmanaged<float, float, float, float, void>)Find("glClearColor");
        _clearStencil = (delegate* unmanaged<int, void>)Find("glClearStencil");
        _colorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)Find("glColorMask");
        _compileShader = (delegate* unmanaged<int, void>)Find("glCompileShader");
        _createProgram = (delegate* unmanaged<int>)Find("glCreateProgram");
        _createShader = (delegate* unmanaged<int, int>)Find("glCreateShader");
        _cullFace = (delegate* unmanaged<int, void>)Find("glCullFace");
        _deleteProgram = (delegate* unmanaged<int, void>)Find("glDeleteProgram");
        _deleteShader = (delegate* unmanaged<int, void>)Find("glDeleteShader");
        _depthFunc = (delegate* unmanaged<int, void>)Find("glDepthFunc");
        _depthMask = (delegate* unmanaged<byte, void>)Find("glDepthMask");
        _detachShader = (delegate* unmanaged<int, int, void>)Find("glDetachShader");
        _disable = (delegate* unmanaged<int, void>)Find("glDisable");
        _drawArrays = (delegate* unmanaged<int, int, int, void>)Find("glDrawArrays");
        _drawArraysInstanced = (delegate* unmanaged<int, int, int, int, void>)Find("glDrawArraysInstanced");
        _drawElements = (delegate* unmanaged<int, int, int, nint, void>)Find("glDrawElements");
        _enable = (delegate* unmanaged<int, void>)Find("glEnable");
        _enableVertexAttribArray = (delegate* unmanaged<int, void>)Find("glEnableVertexAttribArray");
        _framebufferRenderbuffer = (delegate* unmanaged<int, int, int, int, void>)Find("glFramebufferRenderbuffer");
        _framebufferTexture2D = (delegate* unmanaged<int, int, int, int, int, void>)Find("glFramebufferTexture2D");
        _frontFace = (delegate* unmanaged<int, void>)Find("glFrontFace");
        _generateMipmap = (delegate* unmanaged<int, void>)Find("glGenerateMipmap");
        _getError = (delegate* unmanaged<int>)Find("glGetError");
        _linkProgram = (delegate* unmanaged<int, void>)Find("glLinkProgram");
        _pixelStorei = (delegate* unmanaged<int, int, void>)Find("glPixelStorei");
        _polygonOffset = (delegate* unmanaged<float, float, void>)Find("glPolygonOffset");
        _readBuffer = (delegate* unmanaged<int, void>)Find("glReadBuffer");
        _renderbufferStorage = (delegate* unmanaged<int, int, int, int, void>)Find("glRenderbufferStorage");
        _renderbufferStorageMultisample = (delegate* unmanaged<int, int, int, int, int, void>)Find("glRenderbufferStorageMultisample");
        _samplerParameteri = (delegate* unmanaged<int, int, int, void>)Find("glSamplerParameteri");
        _samplerParameterf = (delegate* unmanaged<int, int, float, void>)Find("glSamplerParameterf");
        _scissor = (delegate* unmanaged<int, int, int, int, void>)Find("glScissor");
        _stencilMask = (delegate* unmanaged<int, void>)Find("glStencilMask");
        _texImage2D = (delegate* unmanaged<int, int, int, int, int, int, int, int, nint, void>)Find("glTexImage2D");
        _texParameteri = (delegate* unmanaged<int, int, int, void>)Find("glTexParameteri");
        _texSubImage2D = (delegate* unmanaged<int, int, int, int, int, int, int, int, nint, void>)Find("glTexSubImage2D");
        _uniform1i = (delegate* unmanaged<int, int, void>)Find("glUniform1i");
        _uniformBlockBinding = (delegate* unmanaged<int, int, int, void>)Find("glUniformBlockBinding");
        _useProgram = (delegate* unmanaged<int, void>)Find("glUseProgram");
        _vertexAttribPointer = (delegate* unmanaged<int, int, int, byte, int, nint, void>)Find("glVertexAttribPointer");
        _viewport = (delegate* unmanaged<int, int, int, int, void>)Find("glViewport");
        _clearDepth = (delegate* unmanaged<double, void>)Find("glClearDepth", false);
        _clearDepthf = (delegate* unmanaged<float, void>)Find("glClearDepthf", false);
        _drawBuffer = (delegate* unmanaged<int, void>)Find("glDrawBuffer", false);
        _drawElementsBaseVertex = (delegate* unmanaged<int, int, int, nint, int, void>)Find("glDrawElementsBaseVertex", false);
        _polygonMode = (delegate* unmanaged<int, int, void>)Find("glPolygonMode", false);
        _texBuffer = (delegate* unmanaged<int, int, int, void>)Find("glTexBuffer", false);
        _bindAttribLocation = (delegate* unmanaged<int, int, byte*, void>)Find("glBindAttribLocation");
        _clearBufferfv = (delegate* unmanaged<int, int, float*, void>)Find("glClearBufferfv");
        _debugMessageCallback = (delegate* unmanaged<nint, nint, void>)Find("glDebugMessageCallback", false);
        _deleteBuffers = (delegate* unmanaged<int, int*, void>)Find("glDeleteBuffers");
        _deleteFramebuffers = (delegate* unmanaged<int, int*, void>)Find("glDeleteFramebuffers");
        _deleteRenderbuffers = (delegate* unmanaged<int, int*, void>)Find("glDeleteRenderbuffers");
        _deleteSamplers = (delegate* unmanaged<int, int*, void>)Find("glDeleteSamplers");
        _deleteTextures = (delegate* unmanaged<int, int*, void>)Find("glDeleteTextures");
        _deleteVertexArrays = (delegate* unmanaged<int, int*, void>)Find("glDeleteVertexArrays");
        _drawBuffers = (delegate* unmanaged<int, int*, void>)Find("glDrawBuffers");
        _genBuffers = (delegate* unmanaged<int, int*, void>)Find("glGenBuffers");
        _genFramebuffers = (delegate* unmanaged<int, int*, void>)Find("glGenFramebuffers");
        _genRenderbuffers = (delegate* unmanaged<int, int*, void>)Find("glGenRenderbuffers");
        _genSamplers = (delegate* unmanaged<int, int*, void>)Find("glGenSamplers");
        _genTextures = (delegate* unmanaged<int, int*, void>)Find("glGenTextures");
        _genVertexArrays = (delegate* unmanaged<int, int*, void>)Find("glGenVertexArrays");
        _getActiveUniformBlockName = (delegate* unmanaged<int, int, int, int*, byte*, void>)Find("glGetActiveUniformBlockName");
        _getActiveUniformBlockiv = (delegate* unmanaged<int, int, int, int*, void>)Find("glGetActiveUniformBlockiv");
        _getIntegerv = (delegate* unmanaged<int, int*, void>)Find("glGetIntegerv");
        _getProgramInfoLog = (delegate* unmanaged<int, int, int*, byte*, void>)Find("glGetProgramInfoLog");
        _getProgramiv = (delegate* unmanaged<int, int, int*, void>)Find("glGetProgramiv");
        _getShaderInfoLog = (delegate* unmanaged<int, int, int*, byte*, void>)Find("glGetShaderInfoLog");
        _getShaderiv = (delegate* unmanaged<int, int, int*, void>)Find("glGetShaderiv");
        _getString = (delegate* unmanaged<int, byte*>)Find("glGetString");
        _getStringi = (delegate* unmanaged<int, int, byte*>)Find("glGetStringi");
        _getTexImage = (delegate* unmanaged<int, int, int, int, byte*, void>)Find("glGetTexImage", false);
        _getUniformLocation = (delegate* unmanaged<int, byte*, int>)Find("glGetUniformLocation");
        _readPixels = (delegate* unmanaged<int, int, int, int, int, int, byte*, void>)Find("glReadPixels");
        _shaderSource = (delegate* unmanaged<int, int, byte**, int*, void>)Find("glShaderSource");

        if (missing.Count > 0)
        {
            throw new EngineApiException("OpenGL", $"these functions are missing: {string.Join(", ", missing)}");
        }

        return;

        nint Find(string name, bool isNeeded = true)
        {
            var found = find(name);
            if (found == 0 && isNeeded)
            {
                missing.Add(name);
            }

            return found;
        }
    }

    #region As they are

    public static void ActiveTexture(TextureUnit unit)
    {
        _activeTexture((int)unit);
    }

    public static void AttachShader(int program, int shader)
    {
        _attachShader(program, shader);
    }

    public static void BindBuffer(BufferTarget target, int buffer)
    {
        _bindBuffer((int)target, buffer);
    }

    public static void BindBufferBase(BufferRangeTarget target, int slot, int buffer)
    {
        _bindBufferBase((int)target, slot, buffer);
    }

    public static void BindFramebuffer(FramebufferTarget target, int framebuffer)
    {
        _bindFramebuffer((int)target, framebuffer);
    }

    public static void BindRenderbuffer(RenderbufferTarget target, int renderbuffer)
    {
        _bindRenderbuffer((int)target, renderbuffer);
    }

    public static void BindSampler(int unit, int sampler)
    {
        _bindSampler(unit, sampler);
    }

    public static void BindTexture(TextureTarget target, int texture)
    {
        _bindTexture((int)target, texture);
    }

    public static void BindVertexArray(int vertexArray)
    {
        _bindVertexArray(vertexArray);
    }

    public static void BlendEquationSeparate(BlendEquationMode color, BlendEquationMode alpha)
    {
        _blendEquationSeparate((int)color, (int)alpha);
    }

    public static void BlendFuncSeparate(BlendingFactorSrc source, BlendingFactorDest destination, BlendingFactorSrc sourceAlpha, BlendingFactorDest destinationAlpha)
    {
        _blendFuncSeparate((int)source, (int)destination, (int)sourceAlpha, (int)destinationAlpha);
    }

    public static void BufferData(BufferTarget target, nint size, nint data, BufferUsageHint usage)
    {
        _bufferData((int)target, size, data, (int)usage);
    }

    public static void BufferSubData(BufferTarget target, nint offset, nint size, nint data)
    {
        _bufferSubData((int)target, offset, size, data);
    }

    public static FramebufferErrorCode CheckFramebufferStatus(FramebufferTarget target)
    {
        return (FramebufferErrorCode)_checkFramebufferStatus((int)target);
    }

    public static void Clear(ClearBufferMask mask)
    {
        _clear((int)mask);
    }

    public static void ClearColor(float red, float green, float blue, float alpha)
    {
        _clearColor(red, green, blue, alpha);
    }

    public static void ClearStencil(int value)
    {
        _clearStencil(value);
    }

    public static void ColorMask(bool red, bool green, bool blue, bool alpha)
    {
        _colorMask((byte)(red ? 1 : 0), (byte)(green ? 1 : 0), (byte)(blue ? 1 : 0), (byte)(alpha ? 1 : 0));
    }

    public static void CompileShader(int shader)
    {
        _compileShader(shader);
    }

    public static int CreateProgram()
    {
        return _createProgram();
    }

    public static int CreateShader(ShaderType type)
    {
        return _createShader((int)type);
    }

    public static void CullFace(TriangleFace face)
    {
        _cullFace((int)face);
    }

    public static void DeleteProgram(int program)
    {
        _deleteProgram(program);
    }

    public static void DeleteShader(int shader)
    {
        _deleteShader(shader);
    }

    public static void DepthFunc(DepthFunction function)
    {
        _depthFunc((int)function);
    }

    public static void DepthMask(bool isWritten)
    {
        _depthMask((byte)(isWritten ? 1 : 0));
    }

    public static void DetachShader(int program, int shader)
    {
        _detachShader(program, shader);
    }

    public static void Disable(EnableCap capability)
    {
        _disable((int)capability);
    }

    public static void DrawArrays(PrimitiveType type, int first, int count)
    {
        _drawArrays((int)type, first, count);
    }

    public static void DrawArraysInstanced(PrimitiveType type, int first, int count, int instances)
    {
        _drawArraysInstanced((int)type, first, count, instances);
    }

    public static void DrawElements(PrimitiveType type, int count, DrawElementsType indices, nint offset)
    {
        _drawElements((int)type, count, (int)indices, offset);
    }

    public static void Enable(EnableCap capability)
    {
        _enable((int)capability);
    }

    public static void EnableVertexAttribArray(int location)
    {
        _enableVertexAttribArray(location);
    }

    public static void FramebufferRenderbuffer(FramebufferTarget target, FramebufferAttachment attachment, RenderbufferTarget kind, int renderbuffer)
    {
        _framebufferRenderbuffer((int)target, (int)attachment, (int)kind, renderbuffer);
    }

    public static void FramebufferTexture2D(FramebufferTarget target, FramebufferAttachment attachment, TextureTarget kind, int texture, int level)
    {
        _framebufferTexture2D((int)target, (int)attachment, (int)kind, texture, level);
    }

    public static void FrontFace(FrontFaceDirection direction)
    {
        _frontFace((int)direction);
    }

    public static void GenerateMipmap(GenerateMipmapTarget target)
    {
        _generateMipmap((int)target);
    }

    public static ErrorCode GetError()
    {
        return (ErrorCode)_getError();
    }

    public static void LinkProgram(int program)
    {
        _linkProgram(program);
    }

    public static void PixelStore(PixelStoreParameter name, int value)
    {
        _pixelStorei((int)name, value);
    }

    public static void PolygonOffset(float factor, float units)
    {
        _polygonOffset(factor, units);
    }

    public static void ReadBuffer(ReadBufferMode buffer)
    {
        _readBuffer((int)buffer);
    }

    public static void RenderbufferStorage(RenderbufferTarget target, RenderbufferStorage format, int width, int height)
    {
        _renderbufferStorage((int)target, (int)format, width, height);
    }

    public static void RenderbufferStorageMultisample(RenderbufferTarget target, int samples, RenderbufferStorage format, int width, int height)
    {
        _renderbufferStorageMultisample((int)target, samples, (int)format, width, height);
    }

    /// <summary>
    ///     Copies the colours of the framebuffer that is bound for reading to the one that is bound for drawing. Both are equally large. Samples are averaged.
    /// </summary>
    public static void BlitColors(int width, int height)
    {
        _blitFramebuffer(0, 0, width, height, 0, 0, width, height, (int)ClearBufferMask.ColorBufferBit, (int)BlitFramebufferFilter.Nearest);
    }

    public static void SamplerParameter(int sampler, SamplerParameterName name, int value)
    {
        _samplerParameteri(sampler, (int)name, value);
    }

    public static void SamplerParameter(int sampler, SamplerParameterName name, float value)
    {
        _samplerParameterf(sampler, (int)name, value);
    }

    public static void Scissor(int x, int y, int width, int height)
    {
        _scissor(x, y, width, height);
    }

    public static void StencilMask(int mask)
    {
        _stencilMask(mask);
    }

    public static void TexImage2D(TextureTarget target, int level, PixelInternalFormat stored, int width, int height, int border, PixelFormat format, PixelType type, nint pixels)
    {
        _texImage2D((int)target, level, (int)stored, width, height, border, (int)format, (int)type, pixels);
    }

    public static void TexParameter(TextureTarget target, TextureParameterName name, int value)
    {
        _texParameteri((int)target, (int)name, value);
    }

    public static void TexSubImage2D(TextureTarget target, int level, int x, int y, int width, int height, PixelFormat format, PixelType type, nint pixels)
    {
        _texSubImage2D((int)target, level, x, y, width, height, (int)format, (int)type, pixels);
    }

    public static void Uniform1(int location, int value)
    {
        _uniform1i(location, value);
    }

    public static void UniformBlockBinding(int program, int block, int slot)
    {
        _uniformBlockBinding(program, block, slot);
    }

    public static void UseProgram(int program)
    {
        _useProgram(program);
    }

    public static void VertexAttribPointer(int location, int components, VertexAttribPointerType type, bool isNormalized, int stride, nint offset)
    {
        _vertexAttribPointer(location, components, (int)type, (byte)(isNormalized ? 1 : 0), stride, offset);
    }

    public static void Viewport(int x, int y, int width, int height)
    {
        _viewport(x, y, width, height);
    }

    public static void ClearDepth(double depth)
    {
        Require(_clearDepth, "glClearDepth");
        _clearDepth(depth);
    }

    public static void ClearDepth(float depth)
    {
        Require(_clearDepthf, "glClearDepthf");
        _clearDepthf(depth);
    }

    public static void DrawBuffer(DrawBufferMode buffer)
    {
        Require(_drawBuffer, "glDrawBuffer");
        _drawBuffer((int)buffer);
    }

    public static void DrawElementsBaseVertex(PrimitiveType type, int count, DrawElementsType indices, nint offset, int baseVertex)
    {
        Require(_drawElementsBaseVertex, "glDrawElementsBaseVertex");
        _drawElementsBaseVertex((int)type, count, (int)indices, offset, baseVertex);
    }

    public static void PolygonMode(TriangleFace face, PolygonMode mode)
    {
        Require(_polygonMode, "glPolygonMode");
        _polygonMode((int)face, (int)mode);
    }

    public static void TexBuffer(TextureBufferTarget target, SizedInternalFormat format, int buffer)
    {
        Require(_texBuffer, "glTexBuffer");
        _texBuffer((int)target, (int)format, buffer);
    }

    #endregion

    #region With names, texts and lists

    public static void BindAttribLocation(int program, int location, string name)
    {
        fixed (byte* text = Bytes(name))
        {
            _bindAttribLocation(program, location, text);
        }
    }

    public static void ClearBuffer(ClearBuffer buffer, int index, float* color)
    {
        _clearBufferfv((int)buffer, index, color);
    }

    public static void DebugMessageCallback(DebugProc callback, nint user)
    {
        Require(_debugMessageCallback, "glDebugMessageCallback");
        _debugMessageCallback(Marshal.GetFunctionPointerForDelegate(callback), user);
    }

    public static void DrawBuffers(int count, DrawBuffersEnum[] buffers)
    {
        fixed (DrawBuffersEnum* list = buffers)
        {
            _drawBuffers(count, (int*)list);
        }
    }

    public static int GenBuffer()
    {
        int name;
        _genBuffers(1, &name);
        return name;
    }

    public static void DeleteBuffer(int name)
    {
        _deleteBuffers(1, &name);
    }

    public static int GenFramebuffer()
    {
        int name;
        _genFramebuffers(1, &name);
        return name;
    }

    public static void DeleteFramebuffer(int name)
    {
        _deleteFramebuffers(1, &name);
    }

    public static int GenRenderbuffer()
    {
        int name;
        _genRenderbuffers(1, &name);
        return name;
    }

    public static void DeleteRenderbuffer(int name)
    {
        _deleteRenderbuffers(1, &name);
    }

    public static int GenSampler()
    {
        int name;
        _genSamplers(1, &name);
        return name;
    }

    public static void DeleteSampler(int name)
    {
        _deleteSamplers(1, &name);
    }

    public static int GenTexture()
    {
        int name;
        _genTextures(1, &name);
        return name;
    }

    public static void DeleteTexture(int name)
    {
        _deleteTextures(1, &name);
    }

    public static int GenVertexArray()
    {
        int name;
        _genVertexArrays(1, &name);
        return name;
    }

    public static void DeleteVertexArray(int name)
    {
        _deleteVertexArrays(1, &name);
    }

    public static void GetActiveUniformBlock(int program, int block, ActiveUniformBlockParameter name, out int value)
    {
        int result;
        _getActiveUniformBlockiv(program, block, (int)name, &result);
        value = result;
    }

    public static string GetActiveUniformBlockName(int program, int block)
    {
        const int longest = 256;
        var text = stackalloc byte[longest];
        int length;
        _getActiveUniformBlockName(program, block, longest, &length, text);
        return Encoding.UTF8.GetString(text, length);
    }

    public static int GetInteger(GetPName name)
    {
        int value;
        _getIntegerv((int)name, &value);
        return value;
    }

    public static void GetProgram(int program, GetProgramParameterName name, out int value)
    {
        int result;
        _getProgramiv(program, (int)name, &result);
        value = result;
    }

    public static string GetProgramInfoLog(int program)
    {
        GetProgram(program, GetProgramParameterName.InfoLogLength, out var length);
        var text = new byte[Math.Max(length, 1)];
        fixed (byte* start = text)
        {
            _getProgramInfoLog(program, text.Length, &length, start);
        }

        return Encoding.UTF8.GetString(text, 0, length);
    }

    public static void GetShader(int shader, ShaderParameter name, out int value)
    {
        int result;
        _getShaderiv(shader, (int)name, &result);
        value = result;
    }

    public static string GetShaderInfoLog(int shader)
    {
        GetShader(shader, ShaderParameter.InfoLogLength, out var length);
        var text = new byte[Math.Max(length, 1)];
        fixed (byte* start = text)
        {
            _getShaderInfoLog(shader, text.Length, &length, start);
        }

        return Encoding.UTF8.GetString(text, 0, length);
    }

    public static string GetString(StringName name)
    {
        return Marshal.PtrToStringUTF8((nint)_getString((int)name));
    }

    public static string GetString(StringNameIndexed name, int index)
    {
        return Marshal.PtrToStringUTF8((nint)_getStringi((int)name, index));
    }

    public static void GetTexImage(TextureTarget target, int level, PixelFormat format, PixelType type, byte[] pixels)
    {
        Require(_getTexImage, "glGetTexImage");
        fixed (byte* start = pixels)
        {
            _getTexImage((int)target, level, (int)format, (int)type, start);
        }
    }

    public static int GetUniformLocation(int program, string name)
    {
        fixed (byte* text = Bytes(name))
        {
            return _getUniformLocation(program, text);
        }
    }

    public static void ReadPixels(int x, int y, int width, int height, PixelFormat format, PixelType type, byte[] pixels)
    {
        fixed (byte* start = pixels)
        {
            _readPixels(x, y, width, height, (int)format, (int)type, start);
        }
    }

    public static void ShaderSource(int shader, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* start = bytes)
        {
            var lines = start;
            var length = bytes.Length;
            _shaderSource(shader, 1, &lines, &length);
        }
    }

    #endregion

    // OpenGL reads a name until the first zero.
    private static byte[] Bytes(string name)
    {
        return Encoding.UTF8.GetBytes(name + '\0');
    }

    // Calling what is not there would end the program without a word.
    private static void Require(void* function, string name)
    {
        if (function == null)
        {
            throw new EngineApiException("OpenGL", $"this kind of OpenGL has no {name}");
        }
    }
}
