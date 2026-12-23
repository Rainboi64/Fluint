// 
// GLFWWindowConfiguration.cs
// 
// Copyright (C) 2023 Yaman Alhalabi

using Fluint.Layer.Configuration;

namespace Fluint.Graphics.API.Common.Windowing;

[Configuration("Windowing")]
public class GlfwWindowConfiguration : IConfiguration
{
    public GlfwWindowConfiguration()
    {
        NumberOfSamples = 4;
    }

    public int NumberOfSamples
    {
        get;
        set;
    }
}
