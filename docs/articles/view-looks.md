# Looks: how a view draws the level

Every view of the map editor has a **look**. The words in its corner say which one. A click on them opens the list. The menu **View** has
the same list for the view the mouse was in last, **L** goes to its next look (`map.look.next` in the settings for keys), and
`map-look front blueprint` or, by the number of the [view](views.md), `map-look 3 blueprint` sets one from the console. `map-look` alone
lists them all.

As many views as you open, as many looks you can have, also of two views in the same direction. The look is a part of the view, so it is
kept with your layout and your saved workspaces, and undoing the layout undoes it. It is not in the level, and nobody else in the same
level sees it. A view in which nothing was chosen shows Materials in 3D and Lines in the flat directions.

| | |
|---|---|
| ![Materials](images/looks/materials.png) | **Materials** `materials`: images and colours, in the light |
| ![Colours](images/looks/colours.png) | **Colours** `colours`: the same without the images |
| ![Solid](images/looks/solid.png) | **Solid** `solid`: one grey, so that only the shape counts |
| ![Lines](images/looks/lines.png) | **Lines** `lines`: outlines wide, inner edges thin, far things faint, and nothing that is behind something else |
| ![Lines from the front](images/looks/lines-front.png) | the same from the front |
| ![Wireframe](images/looks/wireframe.png) | **Wireframe** `wireframe`: all edges |
| ![X-ray](images/looks/xray.png) | **X-ray** `xray`: faces that one can see through |
| ![Blueprint](images/looks/blueprint.png) | **Blueprint** `blueprint`: visible and hidden edges, the weaker the more is in front of them |
| ![Sketch](images/looks/sketch.png) | **Sketch** `sketch`: drawn by hand, in flat colours without light and shadow |

The selection, handles, grid, measures and what is being made are drawn over every look in the same way. A click takes what is in front
in every look, and another click on the same spot takes the next thing behind it.

## Writing your own

A look is a class in any module that references `Fluint.Layer`. This is all of Wireframe:

```csharp
[ViewLook("wireframe", "Wireframe", 50, Description = "All edges, also those that are behind something.")]
public sealed class WireframeLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawLines(new LinePass { Test = LookDepth.Any, Opacity = 0.85f });
    }
}
```

And this one shows how high everything is, with a dark line every half metre:

```csharp
using Fluint.Layer.Levels.Looks;

[ViewLook("heights", "Heights", 200, Description = "How high everything is, with a line every half metre.")]
public sealed class HeightsLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass
        {
            Name = "heights",
            Shader = """
                     float height = world(pixel, depth).y;
                     vec3 tint = mix(vec3(0.15, 0.35, 0.6), vec3(0.95, 0.6, 0.25), clamp(height / 6.0, 0.0, 1.0));
                     float to_line = abs(fract(height * 2.0 + 0.5) - 0.5) / 2.0 / metres(depth);
                     float line = abs(normal.y) < 0.99 ? clamp(1.5 - to_line, 0.0, 1.0) : 0.0;
                     out_color = vec4(tint * light(normal) * (1.0 - 0.6 * line), 1.0);
                     """
        });
    }
}
```

![Heights](images/looks/heights.png)

It is in the list as soon as its module is there. With `--hotswap` a module can be changed while Fluint runs, see
[Replacing modules while Fluint runs](module-hot-swap.md).

`Draw` says which passes make the picture. The editor carries them out afterwards:

| | |
|---|---|
| `DrawFaces` | all faces. Without a shader they are drawn as in Materials |
| `DrawLines` | all edges, as wide as you say |
| `DrawScreen` | every pixel once, usually from what other passes have drawn |
| `Target`, `DepthTarget` | pictures of its own for `Into`, `Inputs` and `Depth` |
| `DrawGround` | the grid on the ground, for a look that wants something over it |

A shader is the inside of one GLSL function that sets `out_color`. What it can use, such as `color`, `normal`, `depth`, `light()` and
`surface()`, is written at `LookPass`, `FacePass` and `LinePass`. It runs on every backend.

Rules:

- **Remember nothing about a view.** Several views can have the same look, and a new version of the module can replace it at any time.
- **Take colours from the theme**: `theme_pane`, `theme_text` and so on, or `frame.ColorOf`.
- **Draw the faces as seldom as you can.** Every `DrawFaces` and `DrawLines` goes through all that the view sees. Copies and living things
  stay cheap by themselves.
- **Give lines a `Fading`** when all edges are drawn. Lines that are short on the screen are then not even sent to the graphics card.
- **Only read `frame.Time` if something moves.** A view whose picture stays the same is not drawn again, and one that asked for the time
  always is.
- While the person is inside of a group or block, `Draw` is called a second time with `IsInside`, for what is inside.

When a look throws or its shader does not compile, the view shows Materials and the status bar says what is wrong; `map-look` keeps
saying it. The look is tried again as soon as its module is replaced. Without the module `Fluint.Levels.Looks`, only Materials is left.

## How the lines are drawn

Lines, Blueprint and Sketch come from an idea in *GPU Gems 2*, chapter 15, "Blueprint Rendering and Sketchy Drawings" by Marc Nienhaus
and Jürgen Döllner: draw the depth and direction of the surfaces into pictures, and get the drawing from those. Several things are done
in another way:

| The chapter | Fluint |
|---|---|
| finds edges where depth or direction jumps from pixel to pixel | draws the edges of the blocks as smooth lines. Each looks into the picture of the surfaces on both of its sides, and so knows whether it is hidden, an outline or an inner edge. Two blocks that are flat with each other keep the edge between them, and a line can have any width |
| | only where one block sticks into another there is no edge. That line is calculated from the two faces that meet there |
| peels off layer after layer until nothing is left | always four layers. An edge behind more than that is as faint as one behind four |
| draws the edges of every layer | draws every edge once, and counts how many layers are in front of it |
| moves the lookups by noise that belongs to the screen, so that the wavering stays where it is while the picture moves under it | the noise belongs to the points of the level. It is still when the camera is still, and goes along with the walls when it moves. Its waves are about equally long on the screen at any distance |

A large level has more edges than the screen has pixels. Lines does three things about it: edges shorter than a few points are left out;
of a tree or a copy that is far away the inside fades, and it gets a line around it instead; and where lines are still close together,
each of them is weaker.

![Lines in a forest of a hundred thousand pieces, from above](images/looks/lines-forest.png)

`tests/Fluint.Editor.Map.Speed` takes pictures of all looks and measures them. Milliseconds of the graphics card on an Apple computer with
Metal, at 3200 by 1800 points, with everything in view:

| | House, 3D | Forest of 100,000 pieces, 3D | the forest from the front | the forest in four views |
|---|---|---|---|---|
| Materials | 0.6 | 5.0 | 6.0 | 6.5 |
| Colours | 0.6 | 5.1 | 6.3 | 6.9 |
| Solid | 0.4 | 5.0 | 6.2 | 6.4 |
| Lines | 3.4 | 12.8 | 14.1 | 15.7 |
| Wireframe | 0.3 | 5.7 | 8.2 | 16.1 |
| X-ray | 0.6 | 5.4 | 8.0 | 7.5 |
| Blueprint | 3.6 | 20.8 | 30.5 | 32.1 |
| Sketch | 4.0 | 12.8 | 13.9 | 13.4 |

A view in which nothing changes is not drawn again and costs nothing.
