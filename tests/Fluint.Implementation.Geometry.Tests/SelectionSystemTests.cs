using Fluint.Editor.Base;
using Fluint.Layer.Editor;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class EditorModeManagerTests
{
    [Fact]
    public void ToggleMode_StartsObject_SwitchesToEdit()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_StartsEdit_SwitchesToObject()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode(); // → Edit
        mgr.ToggleMode(); // → Object
        Assert.Equal(EditorMode.Object, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_FiresModeChangedWithNewMode()
    {
        var mgr = new EditorModeManager();
        EditorMode? fired = null;
        mgr.ModeChanged += m => fired = m;
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, fired);
    }
}
