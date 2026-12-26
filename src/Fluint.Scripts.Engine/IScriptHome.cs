//
// IScriptHome.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>What a script has around it when it is on an object of a level that plays. One that runs on the level itself has none.</summary>
internal interface IScriptHome
{
    /// <summary>The object that it is on.</summary>
    ScriptBlock Self
    {
        get;
    }

    /// <summary>What a joint that somebody points at does now, or null. Several may ask at once.</summary>
    JointNow? Joint(ScriptBlock joint);

    /// <summary>A setting of a script on an object or in a copy, as it was before the moment, or null when none has it. Several may ask at once.</summary>
    object? SettingOf(ScriptBlock item, string name);

    /// <summary>Gives the scripts of an object or a copy another value for a setting. Called when the moment is carried out.</summary>
    void Give(ScriptBlock item, string name, object value);

    /// <summary>Whether a key is held for its object. Several may ask at once.</summary>
    bool IsKeyHeld(Key key);

    /// <summary>A place on a surface of the level as it was before the moment, see <see cref="ISurface.Find" />. Several may ask at once.</summary>
    SurfacePoint? On(Vector3 point, Vector3 along);

    /// <summary>Passes something on to whom it is for. Called when the moment is carried out.</summary>
    void Tell(ScriptSignal signal);

    /// <summary>Takes something over with the keyboard, or with none gives it back. Called when the moment is carried out.</summary>
    void TakeOver(ScriptBlock block);

    /// <summary>Lets the view go along with something. Called when the moment is carried out.</summary>
    void Follow(ScriptBlock block, double distance, double height, double soft);
}
