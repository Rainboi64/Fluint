# Rooms to look for light that comes through walls

Eight rooms in a row. Every second one has a lamp, and nothing is above the walls, so the others have to be exactly as dark as without lamps: at most 2 of 255 brighter, in every picture.

- `open-<thickness in cm>-<degrees>-<position>.json`: without a roof. The size of the ground and the length of the long walls differ in the eight positions, so that places where light is known lie elsewhere each time. One position alone can be good by chance.
- `roof.json`: to be added to any of them, for closed rooms. `views-<degrees>.txt` has two cameras for each dark room: room, corner, from and to.
- `seam-one.json` and `seam-many.json`: the same room of single blocks and of many. Both have to look the same.
- `round.json`: columns with 32 sides. No side may be seen by itself.

Pictures are only right when the graphics card has nothing else to do.
