//
// PictureQuality.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels.Looks;

/// <summary>How much a look may ask of the graphics card.</summary>
public enum PictureQuality
{
    /// <summary>Balanced, or quick on a computer that turns out to be too slow for that. Looks never see this one.</summary>
    Automatic,

    /// <summary>As few passes as possible, and nothing is refined.</summary>
    Quick,

    /// <summary>Smooth while the camera moves, and refined when it stands still.</summary>
    Balanced,

    /// <summary>The same, but refined until nobody can see a difference any more.</summary>
    Best
}
