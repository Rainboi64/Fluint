//
// ILevelVisit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Somebody in a level who changes nothing in it: they look around, walk through it, and while it runs they take things with the mouse and throw them.
///     For a program that has no editor around the level, such as a player.
/// </summary>
/// <remarks>
///     <para>
///         It shows <see cref="LevelWorkspace.Current" />, with the cameras, keys and overlays of the map editor. <see cref="ILevelRunner" /> has Play and Stop;
///         the time of the level goes on with every picture. It uses <see cref="LevelWorkspace.Map" /> as the editor does, so there is one of the two at a time.
///     </para>
///     <para>
///         Dragging with the left button takes what moves, and elsewhere it circles around what is under the pointer. The other buttons, the wheel and the fingers do what they do in
///         the 3D view of the editor.
///     </para>
///     <para>Whoever asks for one owns it. Everything here belongs to the main thread.</para>
/// </remarks>
[Initialization(InitializationMethod.Transient)]
public interface ILevelVisit : IModule, IDisposable
{
    /// <summary>The last thing to tell the person, whether something went wrong, and how many seconds ago that was. Empty when there is nothing.</summary>
    (string Text, bool IsProblem, double Age) Message
    {
        get;
    }

    /// <summary>
    ///     How the person walks through the level, or null when they look at it from outside. Whoever has looked from high above and is on foot now stands where the
    ///     middle of the picture was.
    /// </summary>
    MapWalk? Walk
    {
        get;
        set;
    }

    /// <summary>Which keys do what while one walks, or null when nobody does.</summary>
    string? Hint
    {
        get;
    }

    /// <summary>
    ///     Whether the left button would take what is under the pointer, because the level plays and that moves. What is held is <see cref="LevelMotion.Hand" />.
    /// </summary>
    bool CanTake
    {
        get;
    }

    /// <summary>Moves the camera so that the whole level is in the picture.</summary>
    void ShowAll();

    /// <summary>One frame: hands out the input, lets the time of the level go on and draws it.</summary>
    /// <returns>The picture. It belongs to this object and can be another one the next time.</returns>
    TextureView Draw(VisitFrame frame);
}

/// <summary>What <see cref="ILevelVisit" /> gets for every picture.</summary>
/// <param name="Input">Mouse and keyboard, in points from the top-left corner of the picture.</param>
/// <param name="Fingers">What happened on the touchpad or the screen.</param>
/// <param name="Time">Seconds since the last picture.</param>
/// <param name="Size">In points.</param>
/// <param name="Scale">Pixels per point.</param>
/// <param name="HasInput">False while something else has the mouse and the keyboard.</param>
/// <param name="Look">The name of an <see cref="IViewLook" />.</param>
public sealed record VisitFrame(IInputManager Input, GestureSnapshot Fingers, double Time, Vector2 Size, Vector2 Scale, bool HasInput = true, string Look = ViewLooks.Materials)
{
    /// <summary>
    ///     The fingers are on the screen itself and not on a touchpad: one is the pointer with its left button, which nobody can hold in the middle of the picture, and what
    ///     two do is what they would do to a photo.
    /// </summary>
    public bool IsTouch
    {
        get;
        init;
    }
}
