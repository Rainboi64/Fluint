//
// ImGuiPuppet.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using Fluint.Graphics.API.Common.Input;
using Fluint.Layer.Configuration;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;
using ImGuiNET;
using MouseButton = Fluint.Layer.Input.MouseButton;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Graphics.API.Common.UI;

/// <summary>
///     Draws Dear ImGui. It uses the same factory and command list as every other renderer, so a new backend gets
///     its UI for free.
/// </summary>
public class ImGuiPuppet : IPuppet
{
    private readonly IWindowCapture _capture;
    private readonly IConfigurationManager _configurationManager;
    private readonly GraphicsDeviceBase _device;
    private readonly IGraphicsFactory _factory;
    private readonly ILogger _logger;
    private readonly List<char> _pressedChars = [];
    private ICommandList _commandList;
    private IConstantBuffer _constants;
    private ITexture _fontTexture;
    private float _fontScale = 1;
    private bool _frameBegun;
    private IIndexBuffer _indexBuffer;
    private ushort[] _indices = new ushort[4096];
    private IPipeline _pipeline;
    private Shader _pixelShader;
    private IBlendState _premultipliedBlend;
    private IBlendState _straightBlend;
    private IVertexBuffer _vertexBuffer;
    private Shader _vertexShader;
    private ImDrawVert[] _vertices = new ImDrawVert[4096];
    private IWindow _possessedWindow;
    private Vector2 _scaleFactor = Vector2.One;
    private int _windowHeight;
    private int _windowWidth;

    public ImGuiPuppet(ILogger logger, IConfigurationManager configurationManager, IGraphicsDevice device,
        IGraphicsFactory factory, IWindowCapture capture)
    {
        _logger = logger;
        _configurationManager = configurationManager;
        _device = GraphicsDeviceBase.From(device);
        _factory = factory;
        _capture = capture;
    }

    public void SetPossessed(IWindow possessor)
    {
        _possessedWindow = possessor;
    }

    public void OnLoad()
    {
        _windowWidth = _possessedWindow.Size.X;
        _windowHeight = _possessedWindow.Size.Y;

        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);

        var io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;

        LoadFonts();
        CreateDeviceResources();
        SetPerFrameImGuiData(1f / 60f);

        ImGui.NewFrame();
        _frameBegun = true;
    }

    /// <summary>
    ///     Draws the letters into the font texture with as many pixels as the display has. ImGui works in window points;
    ///     on a Retina display one point is two pixels, and letters drawn at half the size would be blurred when stretched.
    /// </summary>
    private void LoadFonts()
    {
        var config = _configurationManager.Get<UIConfiguration>();
        var io = ImGui.GetIO();
        io.Fonts.Clear();
        io.FontGlobalScale = 1 / _fontScale;

        unsafe
        {
            var builder =
                new ImFontGlyphRangesBuilderPtr(ImGuiNative.ImFontGlyphRangesBuilder_ImFontGlyphRangesBuilder());

            builder.AddRanges(io.Fonts.GetGlyphRangesDefault());

            builder.AddText(
                "Α α Β β Γ γ Δ δ Ε ε Ζ ζ Η η Θ θ Ι ι Κ κ Λ λ Μ μ Ν ν Ξ ξ Ο ο Π π Ρ ρ Σ σ ς Τ τ Υ υ Φ φ Χ χ Ψ ψ Ω ω");

            // The signs of running text: Fluint shortens with them, and the answers of an agent are full of them.
            builder.AddText("… – — ‘ ’ “ ” • − ≤ ≥ ≠ ≈ € ™");

            builder.BuildRanges(out var ranges);

            foreach (var font in config.Fonts)
            {
                if (!File.Exists(font.FontPath))
                {
                    _logger.Warning("[{0}] Configuration Error font file doesn't exist ({1}, {2})", "ImGuiPuppet",
                        font.FontPath, font.FontSize);
                }

                io.Fonts.AddFontFromFileTTF(font.FontPath, font.FontSize * _fontScale, null, ranges.Data);
            }

            io.Fonts.Build();
        }
    }

    /// <summary>
    ///     ImGui draws its lines with a small picture of a line, one row for each width with one pixel per point. Stretched to a
    ///     Retina display, the edges of every border are smeared over the pixels next to it. So the picture gets as many pixels
    ///     as the display has.
    /// </summary>
    private unsafe void SharpenLines(ImFontAtlasPtr fonts, byte* pixels, int width, int height)
    {
        var scale = (int)MathF.Ceiling(_fontScale - 0.01f);
        var widest = fonts.TexUvLines.Count - 1;
        if (scale < 2)
        {
            return;
        }

        // The widest line fills its row, with one empty pixel on each side.
        var left = (int)MathF.Round(fonts.TexUvLines[widest].X * width);
        for (var line = 1; (line + 2) * scale <= widest + 2; line++)
        {
            ref var place = ref fonts.TexUvLines[line];
            var row = pixels + ((int)(place.Y * height) * width + left) * 4;
            for (var x = 0; x < widest + 2; x++)
            {
                row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = 255;
                row[x * 4 + 3] = (byte)(x >= scale && x < (line + 1) * scale ? 255 : 0);
            }

            (place.X, place.Z) = ((float)left / width, (float)(left + (line + 2) * scale) / width);
        }
    }

    // The scale is not known before the window is shown, and it changes when the window moves to another display.
    private void MatchFontsToDisplay()
    {
        var scale = Math.Max(_scaleFactor.X, _scaleFactor.Y);
        if (!float.IsFinite(scale) || scale < 0.5f || Math.Abs(scale - _fontScale) < 0.01f)
        {
            return;
        }

        _fontScale = scale;
        LoadFonts();
        _fontTexture?.Dispose();
        CreateFontTexture();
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

        var drawData = ImGui.GetDrawData();
        drawData.ScaleClipRects(ImGui.GetIO().DisplayFramebufferScale);
        RenderImDrawData(drawData, null);
        if (_capture.IsWanted)
        {
            Capture(drawData);
        }
    }

    // The window's own image cannot be read back on every backend, so the frame is drawn once more into a texture.
    private void Capture(ImDrawDataPtr drawData)
    {
        try
        {
            var size = new SwapChainDescriptor(_windowWidth, _windowHeight, true, false, SwapEffect.Discard);
            using var picture = _factory.CreateSwapchain(size);
            RenderImDrawData(drawData, picture);
            var pixels = _device.ReadTexture(picture.TextureView);
            if (_device.IsTextureOriginBottomLeft)
            {
                var row = _windowWidth * 4;
                var kept = new byte[row];
                for (var (top, bottom) = (0, _windowHeight - 1); top < bottom; top++, bottom--)
                {
                    pixels.AsSpan(top * row, row).CopyTo(kept);
                    pixels.AsSpan(bottom * row, row).CopyTo(pixels.AsSpan(top * row, row));
                    kept.CopyTo(pixels, bottom * row);
                }
            }

            // What is left of transparency says nothing here: behind the window's image there is nothing.
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            _capture.Deliver(new WindowImage(_windowWidth, _windowHeight, pixels, new Layer.Mathematics.Vector2(_scaleFactor.X, _scaleFactor.Y)));
        }
        catch (Exception exception)
        {
            _capture.Fail(exception);
        }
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
        MatchFontsToDisplay();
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
        _pipeline?.Dispose();
        _vertexShader?.Dispose();
        _pixelShader?.Dispose();
        _constants?.Dispose();
        _vertexBuffer?.Dispose();
        _indexBuffer?.Dispose();
        _fontTexture?.Dispose();
        _pipeline = null;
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

        io.MouseDown[0] = inputManager.IsMouseButtonHeld(MouseButton.Left);
        io.MouseDown[1] = inputManager.IsMouseButtonHeld(MouseButton.Right);
        io.MouseDown[2] = inputManager.IsMouseButtonHeld(MouseButton.Middle);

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
        Dispose();

        _vertexShader = _factory.CreateShaderFromFile(ShaderStage.Vertex, "ui.vert", VertexType.UserInterface, []);
        _pixelShader = _factory.CreateShaderFromFile(ShaderStage.Pixel, "ui.frag", VertexType.UserInterface, []);

        _straightBlend = _factory.CreateBlendState(true,
            Blend.SourceAlpha, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);

        // A viewport image has its colour already multiplied by alpha (see ISwapChain); multiplying it again
        // while compositing would darken every soft edge in it.
        _premultipliedBlend = _factory.CreateBlendState(true,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);

        // The UI is painted in order, back to front, so depth plays no part.
        var noDepth = _factory.CreateDepthStencilState(false, false, ComparisonFunction.Always);

        var scissored = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid,
            isDepthClipEnabled: true,
            isScissorEnabled: true,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false);

        _pipeline = _factory.CreatePipeline(_vertexShader, _pixelShader, _vertexShader.InputLayout, _straightBlend,
            noDepth, scissored, new Viewport(0, 0, 1, 1), PrimitiveTopology.TriangleList);

        _commandList = _factory.CreateCommandList();
        _constants = _factory.CreateConstantBuffer(Matrix.Identity);
        _vertexBuffer = _factory.CreateVertexBuffer(Array.Empty<ImDrawVert>());
        _indexBuffer = _factory.CreateIndexBuffer(Array.Empty<ushort>());

        CreateFontTexture();
    }

    private unsafe void CreateFontTexture()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out var width, out var height, out _);
        SharpenLines(io.Fonts, pixels, width, height);

        _fontTexture = _device.CreateTexture(new TextureDescription(width, height, Format.R8G8B8A8UNorm,
            Filter.Linear, TextureAddressMode.Clamp, false, TextureViewType.ShaderResource));
        _fontTexture.SetData(new ReadOnlySpan<byte>(pixels, width * height * 4).ToArray());

        io.Fonts.SetTexID(_fontTexture.View.Id);
        io.Fonts.ClearTexData();
    }

    private void RenderImDrawData(ImDrawDataPtr drawData, ISwapChain target)
    {
        if (drawData.CmdListsCount == 0 || drawData.TotalVtxCount == 0 || _pipeline == null)
        {
            return;
        }

        var io = ImGui.GetIO();
        UploadGeometry(drawData);

        // Maps window points (origin top left, y down) to clip space (origin in the middle, y up).
        var projection = Matrix.OrthoOffCenterLH(0f, io.DisplaySize.X, io.DisplaySize.Y, 0f, 0f, 1f);

        _pipeline.Viewport = new Viewport(0, 0, _windowWidth, _windowHeight);

        _commandList.Clear();
        if (target != null)
        {
            _commandList.Begin("UI picture", null);
            _commandList.SetRenderTarget(target.TextureView, target.DepthStencilView);
            _commandList.ClearRenderTarget(target.TextureView, new Color4(12 / 255f, 12 / 255f, 12 / 255f, 1f));
            _commandList.End();
        }

        _commandList.Begin("UI", _pipeline);
        if (target != null)
        {
            _commandList.SetRenderTarget(target.TextureView, target.DepthStencilView);
        }

        _commandList.SetConstantBuffer(_constants, 0);
        _commandList.UpdateConstantBuffer(_constants, in projection);
        _commandList.SetVertexBuffer(_vertexBuffer);
        _commandList.SetIndexBuffer(_indexBuffer);
        _commandList.SetSampler(null, 0);

        // All draw lists share one vertex and one index buffer, so each list's own offsets start further in.
        var firstVertex = 0;
        var firstIndex = 0;
        var premultiplied = false;
        nint boundTexture = 0;

        for (var n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            for (var i = 0; i < cmdList.CmdBuffer.Size; i++)
            {
                var command = cmdList.CmdBuffer[i];
                if (command.UserCallback != IntPtr.Zero)
                {
                    throw new NotImplementedException();
                }

                var clip = command.ClipRect;
                var clipWidth = (int)(clip.Z - clip.X);
                var clipHeight = (int)(clip.W - clip.Y);

                // The texture may have been disposed after the UI code asked for it in this frame.
                var texture = _device.FindView(command.TextureId);
                if (clipWidth <= 0 || clipHeight <= 0 || texture == null)
                {
                    continue;
                }

                if (texture.Id != boundTexture)
                {
                    boundTexture = texture.Id;
                    _commandList.SetTexture(texture, 0);
                }

                if (texture.IsPremultiplied != premultiplied)
                {
                    premultiplied = texture.IsPremultiplied;
                    _commandList.SetBlendState(premultiplied ? _premultipliedBlend : _straightBlend);
                }

                _commandList.SetScissorRectangle(new Rectangle((int)clip.X, (int)clip.Y, clipWidth, clipHeight));
                _commandList.DrawIndexed((int)command.ElemCount, firstIndex + (int)command.IdxOffset,
                    firstVertex + (int)command.VtxOffset);
            }

            firstVertex += cmdList.VtxBuffer.Size;
            firstIndex += cmdList.IdxBuffer.Size;
        }

        _commandList.End();
        _commandList.Submit();
        target?.Present();
    }

    /// <summary>
    ///     Joins the vertices and indices of all draw lists into one buffer each. The draws are deferred, so
    ///     refilling a single buffer per list would leave every draw reading the last list.
    /// </summary>
    private unsafe void UploadGeometry(ImDrawDataPtr drawData)
    {
        if (_vertices.Length < drawData.TotalVtxCount)
        {
            _vertices = new ImDrawVert[drawData.TotalVtxCount * 3 / 2];
        }

        if (_indices.Length < drawData.TotalIdxCount)
        {
            _indices = new ushort[drawData.TotalIdxCount * 3 / 2];
        }

        var vertexCount = 0;
        var indexCount = 0;

        for (var n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            new ReadOnlySpan<ImDrawVert>((void*)cmdList.VtxBuffer.Data, cmdList.VtxBuffer.Size)
                .CopyTo(_vertices.AsSpan(vertexCount));
            new ReadOnlySpan<ushort>((void*)cmdList.IdxBuffer.Data, cmdList.IdxBuffer.Size)
                .CopyTo(_indices.AsSpan(indexCount));

            vertexCount += cmdList.VtxBuffer.Size;
            indexCount += cmdList.IdxBuffer.Size;
        }

        _vertexBuffer.Initialize<ImDrawVert>(_vertices.AsSpan(0, vertexCount));
        _indexBuffer.Initialize<ushort>(_indices.AsSpan(0, indexCount));
    }
}
