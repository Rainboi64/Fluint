//
// ILevelLights.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels.Lights;

/// <summary>Finds the lights of a level, for whoever draws it or gives it to another program. Stateless.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelLights : IModule
{
    /// <summary>The light of a level as it is now. What is hidden does not shine.</summary>
    LevelLighting Of(LevelDocument document);

    /// <summary>The sun that an entity is.</summary>
    LevelSun SunOf(PropertyMap properties, Pose pose);

    /// <summary>The lamp that an entity is.</summary>
    LevelLamp LampOf(PropertyMap properties, Pose pose);
}
