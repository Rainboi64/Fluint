using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.GLCommon;

public sealed class GLRasterizerState : IRasterizerState
{
    public GLRasterizerState(CullMode cullMode, FillMode fillMode, bool isDepthEnabled,
        bool isScissorEnabled, bool isMultiSampleEnabled, bool isAntialiasedLineEnabled,
        bool isPolygonOffsetEnabled = false)
    {
        CullMode                 = cullMode;
        FillMode                 = fillMode;
        IsDepthEnabled           = isDepthEnabled;
        IsScissorEnabled         = isScissorEnabled;
        IsMultiSampleEnabled     = isMultiSampleEnabled;
        IsAntialiasedLineEnabled = isAntialiasedLineEnabled;
        IsPolygonOffsetEnabled   = isPolygonOffsetEnabled;
    }

    public CullMode CullMode                  { get; }
    public FillMode FillMode                  { get; }
    public bool     IsDepthEnabled            { get; }
    public bool     IsScissorEnabled          { get; }
    public bool     IsMultiSampleEnabled      { get; }
    public bool     IsAntialiasedLineEnabled  { get; }
    public bool     IsPolygonOffsetEnabled    { get; }

    public void Dispose() { }
}
