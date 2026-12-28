# Looks: how a view draws the level

Every view of the map editor has a **look**. The second button in its corner says which one. A click on it opens all of them in a row; click one, or type
its letter. **Q L** and the letter does the same without the button, and **Q L L** goes back to the look before. The menu **View** has the list for the view the mouse was in last, **L** goes to its next look (`map.look.next` in the settings for keys), and
`map-look front blueprint` or, by the number of the [view](views.md), `map-look 3 blueprint` sets one from the console. `map-look` alone
lists them all.

As many views as you open, as many looks you can have, also of two views in the same direction. The look is a part of the view, so it is
kept with your layout and your saved workspaces, and undoing the layout undoes it. It is not in the level, and nobody else in the same
level sees it. A view in which nothing was chosen shows Sketch in 3D and Lines in the flat directions.

Four of them have a job:

- **Sketch** is for building in 3D: flat colours, quiet lines and no light.
- **Lines** is for the flat views.
- **Blueprint** is for parts that go together: one sees through them, as in a technical drawing.
- **Render** is the finished picture. See [below](#the-finished-picture).

| | |
|---|---|
| ![Sketch](images/looks/sketch.png) | **Sketch** `sketch`: flat colours and thin lines as if drawn by hand, without light and shadow |
| ![Colours](images/looks/colours.png) | **Colours** `colours`: the colours of the materials without their images, in one plain light |
| ![Solid](images/looks/solid.png) | **Solid** `solid`: one grey, so that only the shape counts |
| ![Lines](images/looks/lines.png) | **Lines** `lines`: outlines wide, inner edges thin, far things faint, and nothing that is behind something else |
| ![Lines from the front](images/looks/lines-front.png) | the same from the front |
| ![Wireframe](images/looks/wireframe.png) | **Wireframe** `wireframe`: all edges |
| ![X-ray](images/looks/xray.png) | **X-ray** `xray`: faces that one can see through |
| ![Blueprint](images/looks/blueprint.png) | **Blueprint** `blueprint`: visible and hidden edges, the weaker the more is in front of them |
| ![Render](images/looks/materials.png) | **Render** `materials`: the finished picture, in the light of the level |

The selection, handles, grid, measures and what is being made are drawn over every look except Render in the same way. A click takes what
is in front, and another click on the same spot takes the next thing behind it.

## Cutting a view open

![A house that is cut open](images/looks/cut.png)

Any view can be **cut** by a plane, so that one sees inside. What is in front of the plane is gone from the picture and from clicks. The cut
faces are closed. Each material has a hatching of its own, eight in all, and a little of its colour.

| | |
|---|---|
| Cut the view that the mouse is in, and make it whole again | **C** (`map.section`), or **Cut open** in the menu behind the small arrow in the corner of the view and in the menu **View** |
| Another direction | **Cut across x**, **y** or **z** in the same menu |
| Along a face | **Shift+C** (`map.section.face`) for the face under the mouse, or **Cut along the picked face** for one that is picked in Edit mode |
| See the other half | **Cut away the other side** |
| Move the plane | drag one of its arrows, or the words **Cut z 4 m** in the corner of the view to the right and left. It goes in steps of the grid, and the place is written beside the mouse. **Escape** puts it back |
| From the console, and for agents | `map-cut 3d y 1.5` cuts the 3D view at a height of 1.5 metres, `--flip` cuts away the other side, `map-cut 3d off` ends it, and `map-cut` alone says where the views are cut |

Where nothing else is said the plane goes through the middle of the selection, or of the level, and what is between it and you is cut away.

The cut belongs to the view like its look: it is kept with the layout, undone with it, not in the level, and nobody else sees it. It works in
every look. What is moved is cut anew in every picture. What only touches the plane from the side that is cut away is gone.

![The same in Render](images/looks/cut-render.png)

In **Render** the cut faces have the darker colour of their material and no hatching. Light comes in where the level is open, so a room can be seen
in the light of the sun without its roof. Such a view has shadows of its own. The arrows are only there while the mouse is near them.

A solid has an inside, a surface such as a ground has none: of it there is only a line. The grid, and a block while it is being
drawn, are not cut.

## Hidden lines

![Lines with hidden lines](images/looks/lines-hidden.png)

In **Lines** the edges behind something can be shown thin and dashed: **Hidden lines** in the menu behind the small arrow, or
`map-look front lines --hidden`. It is off in the beginning, belongs to the view as well, and makes no difference in other looks.

## What is round

![Round things in Sketch](images/looks/round-sketch.png)

A pillar, an arch, a pipe or a vase consists of many flat sides, and nobody wants to see them. So no look draws lines between them. There are only the rims and
the outline, and the light goes over the sides as over one surface. In Edit mode every edge is there.

- **Round** is a row of sides with less than 23.5 degrees from one to the next. A cylinder with 16 sides or more is round, and one with six has its edges. One bend alone, such as
  the ridge of a low roof, is an edge.
- **Where something round ends at a flat face** there is a thin line, a *seam*, in the looks without light: Sketch, Lines, Blueprint, Wireframe and X-ray. Without it a
  rounded block is only an outline. The line goes on over the round edges where those end at a round corner. A pill and a ball have none, because nothing of them is flat.
- **A seam goes away when there is little room** to the next line on the screen: it fades below 12 points and is gone at 4. So the rim of a table top has its lines when
  one is near.
- Hidden lines and views that are cut treat a seam like any other line, only quieter. The looks with light need none.

A cylinder with few sides that is stretched a lot can have both: at its narrow ends the sides turn by more than 23.5 degrees, and there it has edges.

`SolidShading` decides all of this, for the views, `level-picture` and the exports alike. A look of your own asks for seams with `WithSeams` of a `LinePass`, and its shader knows them
by `is_seam`.

## The finished picture

In **Render** there is only the level: no grid, axes, edges, dimensions, guides or cursors of others, no marks of lights, and
no areas that only the game knows about (`trigger`). Doors and other things with a class have their own materials there. The name of the view
comes when the mouse is near it.

One works in it like in every other look: click a block, move it, draw a new one. What the mouse points at, what is selected and what is being changed
is marked over the picture, with its handles. Press `Esc` until nothing is selected, and only the level is left.

A click goes through what the picture does not show. To select a lamp or a `trigger`, choose it in the list of objects or use another look.

`map-screenshot` takes what is on the screen, so of a view in Render it has only the level in it, and what is selected. `level-picture` draws on its own and does not
depend on looks.

## The light

**Render** shows what [the values of a material](materials.md#how-it-reflects-light) say: metal mirrors, glass lets through, plaster is dull.
It is also the look that runs [materials that are scripts](materials.md#a-script-as-a-material). The others show the colour that such a material has on the whole.
The other looks stay simple and quick and do not know the light of the level. Where a material has an image, they show the colour that this image has from far away.

![Steel, brass, glass and paint](images/looks/materials-metal.png)

- **The sun is an object of the level.** Menu **Add**, `sun`. It has an arrow that shows where the light goes, is turned like anything else
  with the usual tools, and Details has its direction as on a compass, its slope, strength and colour. It is saved, undone, shared and
  exported like any other object. Where it stands does not matter. Of several, the oldest that is not hidden counts.
- **Without a sun there is a white one**, from the front, the right and above.
- **Lamps** are the entities `light`, with a strength and a colour. At a distance of one metre a strength of 1 is as bright as the sun.
- **Without a sky everything around is grey**, brightest at the horizon and darker below. The level does not mirror itself.
- **Without a sky metal mirrors white panels** as well: one above, three upright ones and two low ones, as somebody puts them around a product to take a picture of it.
  They light nothing, and the rougher something is, the less it shows them. A plain white wall is as bright as without them.
- **Every lamp stops at walls** and throws shadows. What glows and is around a lamp lets its light out. A lamp shines as far as white paper is still a hundredth as bright as in the sun:
  one of strength 1 ten metres, one of strength 4 twenty. What is farther away does not ask for it.

Fluint adds no colour: a white wall without a sun or lamp of the level has the same red, green and blue.

**The sky is an object of the level**, like the sun: menu **Add**, `sky`. Without one there is none, and the light around stays grey. Where it stands does not matter.

![A sky over the house with a garden](images/looks/sky.jpg)

- It is calculated from the air of the earth and follows the sun of the level: blue at noon, red where the sun goes down, dark when it is gone. The sun gets its colour from the air
  too. Turn the sun, and the time of day changes.
- **Haze** says how much dust and water is in the air, from the blue of a high mountain to a white day. **Strength** makes the sky brighter or darker beside the sun.
- It lights what sees it, and metal mirrors it. Sixteen small pictures of the level from all over the sky say how much of it each place sees, so a room is not blue under its ceiling.
- The land below the horizon is grey. Flat views and a group that somebody is inside of show no sky behind it.

After Hillaire, *A Scalable and Production Ready Sky and Atmosphere Rendering Technique* (2020). There is no moon and there are no stars. For a night, let the sun set and give lamps the word.

**Light goes from wall to wall.** The sun on a wooden floor makes the ceiling above it warm, a red wall makes the white one beside it a little red, and an arcade that the sun does not
reach is lit by the ground in front of it. Black gives nothing back. There is nothing to set: it is there in every 3D view and flat view in Render.

![A room without the light from its walls, and with it](images/looks/from-walls.jpg)

- **It comes within a moment and gets finer.** A level that you open has its first light after a part of a second. In dark places it is still soft and a little too even then, and
  is done after a few seconds, in a large level after half a minute. A picture for an agent or the shell waits for it.
- **While you build** the light stays and follows. What moves takes its light along, a new block begins with the light around it, and nothing goes black or flickers. In this time
  the light only gets what is left of a frame, so moving stays smooth and the light is right a moment later.
- **It is found once for all views** and does not depend on where the camera is. So turning the view changes nothing about it.
- **What is cut away, or outside of the group you are in,** still gives its light, so a room does not become another one when you look into it from above. Only what is hidden is gone.

How it works: on every face there are places half a metre apart, further in a very large level. Each sends rays in all directions, 16 at a time, and asks what they meet how much light that has.
That is the light of the sun, the lamps and what came from other walls the time before, so it has gone one wall further with every round. Rays follow the real faces of the level, kept as boxes in
boxes, so no light comes through a wall, however thin. Between places the light is mixed, but only between those of the same face with nothing in between. As long as a place knows
only a few directions, more of them are mixed, and less with every round. That light is added in every corner is an old idea: Goral and others, *Modeling the Interaction of Light Between Diffuse Surfaces* (1984). Finding it with rays on places that stay where they are
is as in Majercik and others, *Dynamic Diffuse Global Illumination with Ray-Traced Irradiance Fields* (2019), only that the places are on the faces here and not in the air, where they
would see through walls.

It needs up to 40 MB on the graphics card. When more is in a level, the places are further apart. Where there is no light from walls there is a little grey light instead, as in other looks:

- with **Quality: Quick**,
- in a level with more than 20,000 pieces,
- in a 3D view with **mist** in the level,
- on **glass**, which only gets the sky. It lets light through as if it was not there.

**Mist** is an object too, `mist`. It is thickest where it stands and below, and gets thinner above.

![Mist in the old street](images/looks/mist.jpg)

- **Distance** is how far one can see in it, **Height** how fast it gets thinner above, and **Color** its own colour.
- The sun makes rays in it where something throws a shadow, and it is brightest towards the sun. A look can ask for that with `frame.LitMistOf(surfaces)`. Lamps make no rays.
- What is mist and what is not is calculated exactly for each pixel and needs no steps (Quílez, *Better Fog*, 2010). Only the rays take samples.

**How bright a picture is.** Without a sky as bright as the lights of the level make it, always. Under a sky a view gets used to the light, as an eye does: a dark courtyard gets brighter,
but stays darker than one in the sun. **Brighter** and **Darker** in the menu of the view, or `map-look --exposure 1`, set it by hand instead, in half steps; one step is twice as bright.
**Brightness: by itself** or `--exposure auto` goes back.

**Corners are darker**, and what stands on something touches it. For each place Render looks in the picture itself how high the horizon is around it, up to 0.7 metres away, and
how much light from all around comes in above that. A mirror in a corner shows less of the surroundings too. Only the light from all around gets weaker, not that of the sun and
the lamps, which have shadows. After Jimenez and others, *Practical Real-Time Strategies for Accurate Indirect Occlusion* (2016). What the picture does not show, such as the back of
something, takes no light away. Every look can ask for it with `frame.OpennessOf(surfaces)`.

**Shadows of the sun are sharp where they begin and soft far away**, because the sun is a disc and no point. How large it is in the sky is the value **Size** on the sun, 1.5 degrees
when nothing is said. Close to a pot its shadow has every leaf; nine metres below a roof the edge is 20 centimetres wide, and the single tiles are gone. After Fernando, *Percentage-Closer
Soft Shadows* (2005). Every look can ask for it with `frame.SunlitOf(surfaces)`. What is behind glass has shadows that are sharp everywhere.

**The picture gets better while the camera stands still.** While something moves it is drawn once, with four samples in every pixel. Then the same picture is drawn 15 more times in the
next frames, each time shifted by another part of a pixel, with corners and soft shadows asked in other places, and all of them are mixed. So edges, thin things and shadows get
finer and never flicker. After a quarter of a second it is done, and the view costs nothing. Pointing at something or selecting it does not begin again. Pictures for agents and
for the shell wait until it is done.

| Quality | in the menu behind the small arrow of a view in Render, in the menu **View**, or `map-look --quality best` |
|---|---|
| **Automatic** | balanced, and quick from then on when moving the camera takes more than 30 milliseconds for each picture |
| **Quick** | no light from wall to wall, no dark corners, sharp shadows, and nothing gets better |
| **Balanced** | all of it, 16 times |
| **Best** | all of it, 64 times |

It belongs to the view and is kept with the layout.

**From light to the screen.** Render adds up amounts of light, in numbers with 16 bits, and makes a picture of them at the very end. So what is behind glass and what is on
the edge of a face are mixed as light mixes. What the screen can show comes out as it is. What is brighter is pressed together and goes softly over into white, without another
hue. This is the bright half of the curve [Khronos PBR Neutral](https://github.com/KhronosGroup/ToneMapping/tree/main/PBR_Neutral). Its dark half is left out: it is made for a
product before a white wall, and in a room it makes black iron blue. At last each pixel gets half a step more or less, so that soft light on a wall has no bands.

What it does not do:

- Glass shows sharp shadows of the sun. Metal mirrors the sky and not the room it stands in.
- Light that a mirror or glass collects somewhere is not there, and what glows lights nothing around it.
- At most 16 lamps shine in a view, those that are brightest where the camera is.
- Things to look through throw no shadow, and several behind each other are not sorted.
- Shadows are pictures of 2048 by 2048 points: one for the whole level, and in a 3D view a finer one of where it looks, 16 metres wide when the camera is close and up to 128 when it
  is far away. Outside of that they are coarse in a very large level. The four strongest lamps of a level have six pictures of 512 by 512 each, the others of 256 by 256, so their shadows are
  coarser.

Shadows are drawn again only when the level, a light or the place of the finer picture has changed, not when the camera moves a
little.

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
| `DrawFaces` | all faces. Without a shader they are drawn as in Render |
| `DrawLines` | all edges, as wide as you say |
| `DrawScreen` | every pixel once, usually from what other passes have drawn |
| `Target`, `DepthTarget` | pictures of its own for `Into`, `Inputs` and `Depth` |
| `Refine`, `Round`, `Kept` | draws the same picture again while nothing changes, says which time it is, and gives a target that keeps what is in it from one time to the next. Mix with the part `1.0 / (frame_round + 1.0)` and every time counts the same |
| `Quality` | how much the person lets a look ask for |
| `Lighting` | the sun, the lamps, the sky and the mist of the level |
| `Exposure` | how much brighter somebody wants the picture |
| `LitMistOf` | how much of the mist before each place is in the sun |
| `OpennessOf`, `SunlitOf` | how open each place is, and how much of the sun reaches it, see [The light](#the-light) |
| `SmoothTarget` | the same with four samples in every pixel, for colours of faces with smooth edges. Whoever reads it gets the average. Numbers such as depths belong into a `Target`, because the average of two depths is a place where nothing is |
| `DrawGround` | the grid on the ground, for a look that wants something over it |

A shader is the inside of one GLSL function that sets `out_color`. What it can use, such as `color`, `normal`, `depth`, `light()` and
`surface()`, is written at `LookPass`, `FacePass` and `LinePass`. It runs on every backend.

`WithLight = true` gives a pass the sun, its shadows, the lamps and the grey around. This look shows only where the sun arrives:

```csharp
frame.DrawFaces(new FacePass
{
    WithLight = true,
    Shader = "out_color = vec4(vec3(0.2 + 0.8 * max(dot(normal, to_sun), 0.0) * sunlight(point, normal)), 1.0);"
});
```

`reflect_light()` is what Render itself uses. `FacePass.Which` draws only the solid faces or only those to look through.

`frame.StyleSection` says what cut faces look like where the usual ones do not go with a look, as on the paper of Blueprint. The cutting is
not a matter of the look: the passes get the level as it is left. `frame.ShowsHidden` tells whether the person wants to see hidden lines.

`Letter = Key.H` in `ViewLook` is the key after `Q L`. No two looks can have the same, and `L` is the way back to the look before. Without one, a look gets a
letter of its name that is free.

With `IsFinished = true` in `ViewLook` the views of a look are finished pictures like Render. Whatever a module draws over the views with `IMapOverlay` is
absent in finished pictures by itself; `IMapContext.IsFinished` tells which view is which. Tools work in them as everywhere.

Rules:

- **Remember nothing about a view.** Several views can have the same look, and a new version of the module can replace it at any time.
- **Take colours from the theme**: `theme_pane`, `theme_text` and so on, or `frame.ColorOf`.
- **Draw the faces as seldom as you can.** Every `DrawFaces` and `DrawLines` goes through all that the view sees. Copies stay
  cheap by themselves.
- **Ask only about lines that may be seen.** A pass whose shader looks by itself whether a line is hidden takes `Test = LookDepth.Near`. Then the
  graphics card leaves out what is well behind something. `LookDepth.Any` is for looks that show hidden lines.
- **Do with one pass over the faces when `frame.IsCrowded`.** Then the level has more than 20,000 pieces. The colours of the faces have steps there, but lines are over nearly all of them.
- **Give lines a `Fading`** when all edges are drawn. Lines that are short on the screen are then not even sent to the graphics card.
- **Only read `frame.Time` if something moves.** A view whose picture stays the same is not drawn again, and one that asked for the time
  always is.
- While the person is inside of a group or block, `Draw` is called a second time with `IsInside`, for what is inside.

When a look throws or its shader does not compile, the view shows the materials with all edges and the line at the bottom says what is wrong; `map-look` keeps
saying it. The look is tried again as soon as its module is replaced. Without the module `Fluint.Levels.Looks`, only Render
is left, and a view that has nothing else shows the materials with all edges, so that one can still work.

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

### Smooth lines

A line on a screen is easily a stair, or it flickers when the camera turns. These things keep it quiet:

- **Every line is calculated, not filled in.** The shader knows both ends of the line on the screen. A pixel asks how far away the line is and takes as much of
  it as it covers, with a soft border of 1.3 pixels. So a line is equally wide in every direction, has round ends, and joins the next one without a gap. After
  Nicolas P. Rougier, *Shader-Based Antialiased, Dashed, Stroked Polylines* (JCGT 2013), and Matt DesLauriers, *Drawing Lines is Hard*. `cover(width)` does it for a look
  of your own.
- **What is thinner than a pixel is not drawn thinner but weaker.** It never breaks into dots.
- **Where lines meet or lie on each other the strongest counts**, and they are not added. A corner has no knot, and the edge between two blocks that touch is one line. For this,
  the lines of the editor (selection, handles in the level, outlines) are drawn into a picture of their own, which is then laid over the view.
- **Whether a line is hidden changes softly.** It is asked at the place of the line and on both of its sides, and each time between two pixels.
- **An outline is stronger than an inner edge**, and one goes over into the other. Something narrow, such as the bar of a railing, has two outlines beside each other. In Lines those are weaker
  and in Sketch finer, so the bar is not one thick stroke. Whether something is narrow is asked a little before and after the place, so a rail stays even where a bar meets it.
- **The grid on the ground is one square.** Each of its pixels calculates how far the next lines are. Where they come close together they go over into an even tone, and at the horizon that fades too. So there is no pattern. After Ben Golus, *The Best Darn Grid Shader (Yet)* (2023).
- **Faces have four samples in every pixel** in every look. The graphics card averages them. Metal, Vulkan, OpenGL and the page in the browser all can.
  Only in a crowd (see below) do Sketch and X-ray go without: in the one lines are over nearly all edges, in the other the faces are too faint to show one.
- **What is drawn over the views** (handles, measures, joint marks, the wheel) has a soft border of one pixel, not one point, so it is as sharp as the text on a sharp screen. Circles have as many sides as
  their size needs.

A large level has more edges than the screen has pixels. Lines does three things about it: edges shorter than a few points are left out;
of a tree or a copy that is far away the inside fades, and it gets a line around it instead; and where lines are still close together,
each of them is weaker.

The edges of tiny things are only a few points long on the screen. For them the depth buffer decides what is hidden, and they are not asked whether they are outlines. Their ends are
short instead of round, because round ends would be half of all that is drawn of them. A level of more than 20,000 pieces is a crowd, and a copy counts with
all that is in it. There all other lines ask at three places instead of up to ten.

![Lines in a forest of a hundred thousand pieces, from above](images/looks/lines-forest.png)

`tests/Fluint.Editor.Map.Speed` takes pictures of all looks and measures them. Milliseconds of the graphics card on an Apple computer with
Metal, at 3200 by 1800 points, with everything in view:

| | House, 3D | Forest of 100,000 pieces, 3D | the forest from the front | the forest in four views |
|---|---|---|---|---|
| Render | 5.0 | 9.1 | 7.6 | 23.3 |
| Sketch | 3.1 | 12.5 | 13.5 | 18.4 |
| Lines | 3.1 | 13.9 | 14.1 | 25.1 |
| Blueprint | 3.0 | 17.0 | 27.0 | 39.8 |
| Colours | 1.3 | 11.6 | 12.1 | 20.6 |
| Solid | 1.3 | 11.1 | 11.8 | 19.2 |
| Wireframe | 1.0 | 10.7 | 18.8 | 42.7 |
| X-ray | 1.2 | 7.8 | 12.6 | 14.8 |

A lamp with shadows adds about a quarter of a millisecond to Render on the whole screen, and nothing where it does not reach.

While a view is not cut, cutting costs nothing. In a forest of 20,000 pieces, moving the plane takes the processor half a millisecond for each
picture, and the graphics card is not busier than without a cut, because it draws less. `--times --cut` measures it.

The smooth edges of the faces are the larger part of what Colours and Solid take in a forest. The numbers of Render are those of **Balanced** while the camera moves.

What the air costs in Render, for one 3D view in milliseconds:

| | without | with a sky | with a sky and mist |
|---|---|---|---|
| House | 5.2 | 4.2 | 5.1 |
| Forest | 9.9 | 10.3 | 11.8 |

A sky can take less than none, because then there are no white panels to mirror. It is calculated when the sun or the air has changed, in about a millisecond, and the sixteen pictures of the level
are drawn when the level has changed: moving a block in the house takes 6.3 milliseconds for a picture with all of it.

A view in which nothing changes is not drawn again and costs nothing.
