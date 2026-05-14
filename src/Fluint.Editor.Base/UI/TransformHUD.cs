using Fluint.Editor.Base.Transform;
using Fluint.Layer.Editor.Transform;

namespace Fluint.Editor.Base.UI;

// Produces a display string for the active transform session.
// Call Draw() from an ImGui render pass once the viewport context
// has an ImGui overlay (currently rendered by the GL layer).
public static class TransformHUD
{
    public static string BuildLabel(TransformSession session)
    {
        if (session == null) return string.Empty;

        var typeLabel = session.Type switch
        {
            TransformType.Translate => "TRANSLATE",
            TransformType.Scale     => "SCALE",
            TransformType.Rotate    => "ROTATE",
            _                       => "?"
        };

        var axisLabel = session.Constraint switch
        {
            AxisConstraint.X      => "X",
            AxisConstraint.Y      => "Y",
            AxisConstraint.Z      => "Z",
            AxisConstraint.LocalX => "LX",
            AxisConstraint.LocalY => "LY",
            AxisConstraint.LocalZ => "LZ",
            _                     => "—"
        };

        return string.IsNullOrEmpty(session.NumericInput)
            ? $"[{typeLabel}]  {axisLabel}"
            : $"[{typeLabel}]  {axisLabel}  |  {session.NumericInput}";
    }
}
