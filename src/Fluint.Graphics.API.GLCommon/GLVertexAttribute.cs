// 
// GLVertexAttribute.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

public readonly struct GLVertexAttribute
{
    public readonly string Name;
    public readonly int Index;
    public readonly VertexAttribType Type;
    public readonly int Components;
    public readonly int Offset;
    public readonly int Stride;

    public GLVertexAttribute(string name, int index, VertexAttribType type, int components, int offset)
    {
        Name = name;
        Index = index;
        Type = type;
        Components = components;
        Offset = offset;

        Stride = type switch
        {
            VertexAttribType.Float => sizeof(float),
            VertexAttribType.UnsignedByte or VertexAttribType.Byte => sizeof(byte),
            VertexAttribType.UnsignedInt or VertexAttribType.Int or VertexAttribType.Fixed or VertexAttribType.UnsignedInt2101010Rev or VertexAttribType.UnsignedInt10F11F11FRev or VertexAttribType.Int2101010Rev => sizeof(int),
            VertexAttribType.UnsignedShort or VertexAttribType.Short => sizeof(short),
            VertexAttribType.Double => sizeof(double),
            VertexAttribType.HalfFloat => sizeof(float) / 2,
            _ => 0,
        };
    }
}