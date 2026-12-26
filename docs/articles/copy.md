# Copy, cut and paste

Cmd or Ctrl with `C`, `X` and `V`, or the **Edit** menu, for everything that is selected.

- **In the same level** every paste is one grid step further to the side than the last one.
- **What was cut out, or comes from another level,** lands where it was.
- Copies get names that are free. What belongs together stays together: groups with everything in them, and joints between things that were copied.
- A joint or a dimension whose other end was not copied and is not in this level is left out.

Several copies in a row are quicker with [Repeat](repeat.md), and copies that go on changing together are [prefabs](prefabs.md).

The clipboard holds text, the same lines as in a [level file](levels.md#level-files). So a copy can also go into another window of Fluint, into the
[page in a browser](browser.md) or into a message.

Agents use the operation `paste` with that text and an `offset`. For copies inside of one level `duplicate` is shorter.
