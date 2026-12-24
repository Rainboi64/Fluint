# Fluint.Editor.Map.Speed

Measures how fast the views of the map editor are, and takes pictures of them to compare. A console program and not a test
project, because it needs a graphics card and the main thread; so it is not in `Fluint.sln`. No window opens that anybody sees.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --scene forest --pieces 100000
```

| | |
|---|---|
| first word | `Metal`, `GL33` or `VK` |
| `--scene` | `forest`: living things. `copies`: copies of prefabs, each of seven blocks. `blocks`: blocks by hand |
| `--pieces N` | how many pieces in all. The limits of Fluint do not count here |
| `--each N` | pieces in one living thing, 1000 unless said |
| `--forms N` | how many different living things or prefabs, 8 unless said. As many as there are things: nothing can be shared |
| `--frames N` | how many frames per line, 40 unless said |
| `--save path` | also two pictures, `path-overview.png` and `path-inside.png` |

Every line is the middle value of its frames at 3200 x 1800 pixels: the time of the processor, the time of the graphics card (only
Metal says it) and both together, from the start until the card is done. In the editor they overlap, so a frame takes about as long
as the longer one.

Pictures before and after a change:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --pictures before
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --pictures after
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- compare before after
```

They show the sample house, trees, copies (also mirrored ones), images on turned and stretched pieces, selections and single pieces
from all four views.
