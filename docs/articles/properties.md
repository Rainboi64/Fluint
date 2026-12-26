# Properties

Everything in a level has properties: its place, its size, its material, the brightness of a light, the speed of a motor. They are described once, and Details, scripts, edits and agents all read that description.

| Who | How |
|---|---|
| a person | in Details |
| a script | with the boxes [get and set](scripts.md#getting-and-setting-what-something-has) |
| an edit | `{"op": "set_properties", "objects": ["axle"], "set": {"motor.speed": 30, "motor.strongest": 200}}` |
| an agent | `item-properties axle` lists them with their value, kind, unit and range |

## Names

What everything has is one word: `place`, `wide`, `high`, `deep`, `material`, `visible`, `class`, `name`, `group`.

What belongs to a part has the part in front: `motor.speed`, `joint_spring.stiffness`, `light.color`. The part alone is a property too, and says whether the thing has it: `motor` is true for a joint with a motor, and `loose` for something that falls.

What is only measured can be read and not set: `joint.at`, `joint.speed` and `joint.force` of a joint, and `going.speed`, `going.turning`, `going.rests` and `going.along` of something that moves.

What an object only has for itself, and no class describes, has `own.` in front: `own.wood`. A number needs no more, for something else its kind follows: `own.label:text`, `own.open:truth`, `own.paint:color`.

## Where they come from

There is no list of them. They are collected from what is there:

- Every component of a level whose values have [`[Value]`](materials.md#describing-values). The name of the component, without `fluint.`, is the part.
- Every entity class of a module, from `IEntityCatalog`. The name of the class is the part.

So a module that brings something new brings its properties, also while Fluint runs, and they are gone when the module is.

A component that somebody can give to a thing and take away again also has `IItemPart`: what it is called, which things can have it, which unit a value has for this one (a hinge counts in degrees and a slider in metres), and what cannot be changed while the level plays, with the reason.

```csharp
[Component("fluint.motor")]
public readonly record struct Motor([property: Value("How fast it turns.")] float Speed) : IItemPart
{
    string IItemPart.Title => "Motor";
    string IItemPart.About => "Moves it while the machine runs.";
    bool IItemPart.Fits(IItem item) => item.TryGet<Joint>(out var joint) && joint.Kind is JointKind.Hinge or JointKind.Slider;
}
```

## While the level plays

What a script sets lies over the level and is not in it. Stop drops it, and "Keep it like this" writes it into the level.

These cannot be changed while the level plays, because the machine is put together from them when Play begins: what a joint joins, its limits, its gears and its cable. Scripts can read them, and the list says why they cannot be set.

A number that is out of its range becomes the nearest one that is allowed. An edit refuses it instead, because whoever types a number wants to know.

## For code

| In `Fluint.Layer.Properties` | |
|---|---|
| `IItemProperties` | all properties, those of one item, and one by its name |
| `ItemProperty` | what it is, `Read`, and `Change`, which says what setting it does |
| `IItem` | something that has properties: `LevelItem` as it is in the level, `WorldObject` as it is while the level plays |
| `ItemChange` | what setting does: put it somewhere, make it larger, paint it, hide it, give it a class or a component |

Whoever has the item carries the change out. An edit writes it into the level, and a level that plays only shows it.
