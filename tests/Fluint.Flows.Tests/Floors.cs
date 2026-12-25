//
// Floors.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Flows.Tests;

// The box from docs/articles/living-things.md. ArticleTests compares it with the article.
[FlowNode("floors", "Cuts every space into floors.")]
[Reach(0)]
[In<Space>("in", "The buildings.")]
[Out<Space>("out", "The floors, the lowest first.")]
public sealed class Floors : FlowNode<Floors.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var building in flow.Read<Space>("in"))
        {
            var number = 1;
            foreach (var floor in building.Slice(LevelAxis.Y, settings.Count))
            {
                flow.Send("out", floor.Named("floor", number++));
            }
        }
    }

    public sealed class Options
    {
        [Value("How many.", Min = 1, Max = 200)]
        public int Count { get; init; } = 3;
    }
}
