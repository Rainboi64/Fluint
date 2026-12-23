//
// ImGuiPuppet.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Fluint.Graphics.API.GLCommon.Input;
using Fluint.Layer.Configuration;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using MouseButton = Fluint.Layer.Input.MouseButton;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Graphics.API.GLCommon.UI;

/// <summary>
///     Draws Dear ImGui with OpenGL. It is written against OpenGL 3.3 only, which every newer context also accepts,
///     so all OpenGL backends share it.
///     <para>
///         It talks to OpenGL directly instead of going through the command list. That is why it sets every piece
///         of state it relies on before drawing: the scene passes that ran before it leave their own state behind.
///     </para>
/// </summary>
public class ImGuiPuppet : IPuppet
{
    private const string VertexSource =
        """
        #version 330 core
        uniform mat4 projection_matrix;
        layout(location = 0) in vec2 in_position;
        layout(location = 1) in vec2 in_texCoord;
        layout(location = 2) in vec4 in_color;
        out vec4 color;
        out vec2 texCoord;
        void main()
        {
            gl_Position = projection_matrix * vec4(in_position, 0, 1);
            color = in_color;
            texCoord = in_texCoord;
        }
        """;

    private const string FragmentSource =
        """
        #version 330 core
        uniform sampler2D in_fontTexture;
        in vec4 color;
        in vec2 texCoord;
        out vec4 outputColor;
        void main()
        {
            outputColor = color * texture(in_fontTexture, texCoord);
        }
        """;

    private readonly IConfigurationManager _configurationManager;
    private readonly GLDevice _device;
    private readonly ILogger _logger;
    private readonly List<char> _pressedChars = [];
    private bool _frameBegun;
    private IWindow _possessedWindow;
    private DeviceObjects _objects;
    private Vector2 _scaleFactor = Vector2.One;
    private int _windowHeight;
    private int _windowWidth;

    public ImGuiPuppet(ILogger logger, IConfigurationManager configurationManager, IGraphicsDevice device)
    {
        _logger = logger;
        _configurationManager = configurationManager;
        _device = GLDevice.From(device);
    }

    public void SetPossessed(IWindow possessor)
    {
        _possessedWindow = possessor;
    }

    public void OnLoad()
    {
        var config = _configurationManager.Get<UIConfiguration>();
        _windowWidth = _possessedWindow.Size.X;
        _windowHeight = _possessedWindow.Size.Y;

        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);

        var io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;

        unsafe
        {
            var builder =
                new ImFontGlyphRangesBuilderPtr(ImGuiNative.ImFontGlyphRangesBuilder_ImFontGlyphRangesBuilder());

            builder.AddRanges(io.Fonts.GetGlyphRangesDefault());

            builder.AddText(
                "Α α Β β Γ γ Δ δ Ε ε Ζ ζ Η η Θ θ Ι ι Κ κ Λ λ Μ μ Ν ν Ξ ξ Ο ο Π π Ρ ρ Σ σ ς Τ τ Υ υ Φ φ Χ χ Ψ ψ Ω ω");

            builder.BuildRanges(out var ranges);

            foreach (var font in config.Fonts)
            {
                if (!File.Exists(font.FontPath))
                {
                    _logger.Warning("[{0}] Configuration Error font file doesn't exist ({1}, {2})", "ImGuiPuppet",
                        font.FontPath, font.FontSize);
                }

                io.Fonts.AddFontFromFileTTF(font.FontPath, font.FontSize, null, ranges.Data);
            }

            io.Fonts.Build();
        }

        CreateDeviceResources();
        SetPerFrameImGuiData(1f / 60f);

        ImGui.NewFrame();
        _frameBegun = true;
    }

    public void OnResize(int width, int height)
    {
        _windowWidth = width;
        _windowHeight = height;
    }

    /// <summary>
    ///     Finishes the ImGui frame and draws it into the window.
    /// </summary>
    public void PreRender(double delay)
    {
        if (!_frameBegun)
        {
            return;
        }

        _frameBegun = false;
        ImGui.Render();
        RenderImDrawData(ImGui.GetDrawData());
    }

    /// <summary>
    ///     Updates ImGui input and IO configuration state.
    /// </summary>
    public void PreUpdate(double delay)
    {
        if (_frameBegun)
        {
            ImGui.Render();
        }

        SetPerFrameImGuiData((float)delay);
        UpdateImGuiInput(_possessedWindow.InputManager);

        _frameBegun = true;
        ImGui.NewFrame();
    }

    public void OnMouseWheelMoved(Layer.Mathematics.Vector2 offset)
    {
        var io = ImGui.GetIO();

        io.MouseWheelH = offset.X;
        io.MouseWheel = offset.Y;
    }

    public void OnTextReceived(int unicode, string data)
    {
        _pressedChars.Add((char)unicode);
    }

    public void DestroyDeviceObjects()
    {
        Dispose();
    }

    /// <summary>
    ///     Frees all graphics resources used by the renderer.
    /// </summary>
    public void Dispose()
    {
        _objects?.Dispose();
        _objects = null;
    }

    /// <summary>
    ///     Sets per-frame data based on the associated window.
    /// </summary>
    private void SetPerFrameImGuiData(float deltaSeconds)
    {
        var io = ImGui.GetIO();

        _scaleFactor = new Vector2(_possessedWindow.ScaleRate.X, _possessedWindow.ScaleRate.Y);

        io.DisplaySize = new Vector2(
            _windowWidth / _scaleFactor.X,
            _windowHeight / _scaleFactor.Y);

        io.DisplayFramebufferScale = _scaleFactor;
        io.DeltaTime = deltaSeconds; // DeltaTime is in seconds.
    }

    private void UpdateImGuiInput(IInputManager inputManager)
    {
        var io = ImGui.GetIO();

        io.MouseDown[0] = inputManager.IsMouseButtonPressed(MouseButton.Left);
        io.MouseDown[1] = inputManager.IsMouseButtonPressed(MouseButton.Right);
        io.MouseDown[2] = inputManager.IsMouseButtonPressed(MouseButton.Middle);

        io.MousePos = new Vector2(inputManager.MouseLocation.X, inputManager.MouseLocation.Y);

        ImGuiKeyboard.Submit(io, inputManager);

        foreach (var c in _pressedChars)
        {
            io.AddInputCharacter(c);
        }

        _pressedChars.Clear();
    }

    private void CreateDeviceResources()
    {
        _objects?.Dispose();
        _objects = new DeviceObjects(_device);

        GL.BindVertexArray(_objects.VertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _objects.VertexBuffer);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _objects.IndexBuffer);

        var stride = Unsafe.SizeOf<ImDrawVert>();

        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);

        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 8);

        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, 16);

        GL.BindVertexArray(0);

        CreateFontTexture();
        CreateProgram();
    }

    private void CreateFontTexture()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out var width, out var height, out _);

        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _objects.FontTexture);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
            (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter,
            (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 0);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, width, height, 0, PixelFormat.Bgra,
            PixelType.UnsignedByte, pixels);
        GL.BindTexture(TextureTarget.Texture2D, 0);

        io.Fonts.SetTexID((IntPtr)_objects.FontTexture);
        io.Fonts.ClearTexData();
    }

    private void CreateProgram()
    {
        var vertex = Compile(ShaderType.VertexShader, VertexSource);
        var fragment = Compile(ShaderType.FragmentShader, FragmentSource);

        GL.AttachShader(_objects.Program, vertex);
        GL.AttachShader(_objects.Program, fragment);
        GL.LinkProgram(_objects.Program);
        GL.GetProgram(_objects.Program, GetProgramParameterName.LinkStatus, out var linked);

        GL.DetachShader(_objects.Program, vertex);
        GL.DetachShader(_objects.Program, fragment);
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);

        if (linked == 0)
        {
            throw new EngineApiException(_device.BackendName,
                $"ImGui shader failed to link:\n{GL.GetProgramInfoLog(_objects.Program)}");
        }

        _objects.ProjectionLocation = GL.GetUniformLocation(_objects.Program, "projection_matrix");
        _objects.FontTextureLocation = GL.GetUniformLocation(_objects.Program, "in_fontTexture");
    }

    private int Compile(ShaderType type, string source)
    {
        var shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out var compiled);

        if (compiled != 0)
        {
            return shader;
        }

        var log = GL.GetShaderInfoLog(shader);
        GL.DeleteShader(shader);
        throw new EngineApiException(_device.BackendName, $"ImGui {type} failed to compile:\n{log}");
    }

    private void RenderImDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.CmdListsCount == 0 || _objects == null)
        {
            return;
        }

        var io = ImGui.GetIO();
        var mvp = Matrix4.CreateOrthographicOffCenter(
            0.0f,
            io.DisplaySize.X,
            io.DisplaySize.Y,
            0.0f,
            -1.0f,
            1.0f);

        drawData.ScaleClipRects(io.DisplayFramebufferScale);

        // Everything this renderer depends on, stated explicitly.
        GL.UseProgram(_objects.Program);
        GL.UniformMatrix4(_objects.ProjectionLocation, false, ref mvp);
        GL.Uniform1(_objects.FontTextureLocation, 0);
        GL.BindVertexArray(_objects.VertexArray);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindSampler(0, 0);

        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Enable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.StencilTest);
        GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
        GL.ColorMask(true, true, true, true);

        var premultipliedBlend = false;

        for (var n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            var vertexSize = cmdList.VtxBuffer.Size * Unsafe.SizeOf<ImDrawVert>();
            var indexSize = cmdList.IdxBuffer.Size * sizeof(ushort);

            // Giving the buffer new storage each time lets the driver hand out fresh memory instead of waiting
            // for draws that still read the old contents.
            GL.BindBuffer(BufferTarget.ArrayBuffer, _objects.VertexBuffer);
            GL.BufferData(BufferTarget.ArrayBuffer, vertexSize, cmdList.VtxBuffer.Data, BufferUsageHint.DynamicDraw);

            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _objects.IndexBuffer);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indexSize, cmdList.IdxBuffer.Data,
                BufferUsageHint.DynamicDraw);

            for (var i = 0; i < cmdList.CmdBuffer.Size; i++)
            {
                var command = cmdList.CmdBuffer[i];
                if (command.UserCallback != IntPtr.Zero)
                {
                    throw new NotImplementedException();
                }

                var texture = (int)command.TextureId;
                GL.BindTexture(TextureTarget.Texture2D, texture);

                // A viewport image has its colour already multiplied by alpha (see ISwapChain); multiplying it
                // again while compositing would darken every soft edge in it.
                var premultiplied = _device.IsPremultiplied(texture);
                if (premultiplied != premultipliedBlend)
                {
                    premultipliedBlend = premultiplied;
                    GL.BlendFunc(premultiplied ? BlendingFactor.One : BlendingFactor.SrcAlpha,
                        BlendingFactor.OneMinusSrcAlpha);
                }

                // ImGui measures the clip rectangle from the top of the window, OpenGL from the bottom.
                var clip = command.ClipRect;
                GL.Scissor((int)clip.X, _windowHeight - (int)clip.W, (int)(clip.Z - clip.X),
                    (int)(clip.W - clip.Y));

                // Each command says where its indices start and what to add to them; a draw list with more than
                // 65535 vertices only works when both are honoured.
                GL.DrawElementsBaseVertex(PrimitiveType.Triangles, (int)command.ElemCount,
                    DrawElementsType.UnsignedShort, (IntPtr)(command.IdxOffset * sizeof(ushort)),
                    (int)command.VtxOffset);
            }
        }

        GL.BindVertexArray(0);
        GL.UseProgram(0);

        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.ScissorTest);
    }

    /// <summary>
    ///     The OpenGL objects of the UI renderer, registered with the device like any other resource so they are
    ///     released with everything else.
    /// </summary>
    private sealed class DeviceObjects : GLResource
    {
        public DeviceObjects(GLDevice device) : base(device)
        {
            VertexArray = GL.GenVertexArray();
            VertexBuffer = GL.GenBuffer();
            IndexBuffer = GL.GenBuffer();
            FontTexture = GL.GenTexture();
            Program = GL.CreateProgram();
        }

        public int FontTexture
        {
            get;
        }

        public int FontTextureLocation
        {
            get;
            set;
        }

        public int IndexBuffer
        {
            get;
        }

        public int Program
        {
            get;
        }

        public int ProjectionLocation
        {
            get;
            set;
        }

        public int VertexArray
        {
            get;
        }

        public int VertexBuffer
        {
            get;
        }

        protected override void Release()
        {
            GL.DeleteVertexArray(VertexArray);
            GL.DeleteBuffer(VertexBuffer);
            GL.DeleteBuffer(IndexBuffer);
            GL.DeleteTexture(FontTexture);
            GL.DeleteProgram(Program);
        }
    }
}
