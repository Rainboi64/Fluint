using Fluint.Layer.Configuration;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Windowing;

[Configuration("Window Configuration", "A Configuration for the display a Fluint Window.", "Windowing")]
public class WindowConfiguration : IConfiguration
{
    public WindowConfiguration()
    {
        VSync = true;
        Resizable = true;
        WindowSize = new Vector2i(1600, 900);
    }

    public bool VSync
    {
        get;
        set;
    }

    public Vector2i WindowSize
    {
        get;
        set;
    }

    public bool Resizable
    {
        get;
        set;
    }

    /// <summary>
    ///     The most frames to draw in a second, or 0 for no limit. Vertical sync is separate: when it is on, the screen sets
    ///     the pace, and when it is off nothing does except this.
    /// </summary>
    public int MaximumFramesPerSecond
    {
        get;
        set;
    }
}