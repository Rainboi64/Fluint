# Fluint.Layer.Ecs

A sparse-set entity component system in the style of [EnTT](https://github.com/skypjack/entt).

It is plain code, not an `IModule`: create a world with `new Registry()`, as many as you need (one per open
project, a preview world, a server world). Modules extend it by defining component structs and writing systems.

It is not used by the editor yet. The older `Fluint.Layer.EntityComponentSystem` is separate and untouched.
The example below is compiled and checked by `ReadmeExampleTests`.

## Example

```csharp
using Fluint.Layer.Ecs;

[Component("demo.position")] public record struct Position(float X, float Y);
[Component("demo.velocity")] public record struct Velocity(float X, float Y);
[Component("demo.hidden")]   public record struct Hidden;           // a tag: no data
public record struct GpuBuffer(object Handle);                      // no name: runtime-only

var world = new Registry();
using var recorder = new ChangeRecorder(world);   // collects every change to shared data

var ball = world.Create();                        // saved and shared
world.Add(ball, new Position(0, 0));
world.Add(ball, new Velocity(1, 2));
world.Add(ball, new GpuBuffer(new object()));     // stays in this process

var gizmo = world.CreateLocal();                  // never saved, never shared
world.Add(gizmo, new Position(5, 5));

// A system: every entity with a Position and a Velocity that is not Hidden.
foreach (var row in world.View<Position, Velocity>().Exclude<Hidden>())
{
    row.Item1.X += row.Item2.X;                   // Item1 is a ref to the Position inside the pool
    row.Item1.Y += row.Item2.Y;
}

world.Get<Position>(ball).X = 10;                 // fast, but nobody is told
world.Set(ball, new Position(10, 0));             // raises signals and a change record
world.Patch<Position>(ball, (ref Position p) => p.Y += 1);

world.Pool<Position>().Changed += (Entity e, in Position before, in Position after) => { /* react */ };

// Replay on a second registry: another peer, or a document being loaded.
var other = new Registry();
foreach (var change in recorder.Changes)
{
    other.Apply(change);
}
// `other` now has the ball, under the same stable id, with Position (10, 1) and Velocity (1, 2).
// It has no gizmo and no GpuBuffer.

// Undo the last change (the Patch).
world.Apply(recorder.Changes[^1].Invert());
```

## The pieces

| Type | What it is |
|---|---|
| `Entity` | A handle: slot index + version. Only valid in one registry, in one process. |
| `StableId` | The identity files and the network use: creating peer + counter. |
| `Registry` | One world. Owns the entities and one pool per component type. |
| `Pool` / `Pool<T>` | The sparse set for one component type, and its values. Carries the typed signals. |
| `View<T1..T4>` | A query: entities that have all the listed types, minus excluded ones. |
| `ComponentAttribute`, `ComponentTypes` | Stable names for component types. |
| `Change`, `ChangeRecorder` | A change described by stable id and type name, and a list of them. |
| `RegistrySnapshot` | A copy of everything shared, as (stable id, type name, value). |

## Rules that are part of the contract

**Threading.** A registry belongs to one thread and has no locks. Another thread gets a `TakeSnapshot()` result,
which is an independent copy. `ComponentTypes` is the only thread-safe part.

**Handles.** `default(Entity)` is `Entity.Null` and never alive. Destroying an entity retires its handle for
good: the slot is reused, most recently destroyed first, with a higher version. Every operation treats a stale
handle as an entity without components (`Has` is false, `Get` throws, `Add` throws, `Remove` and `Destroy`
return false). A handle is not tagged with its registry; do not pass handles between registries.

**Shared or not.** Two independent switches decide what leaves the process:

| | named component (`[Component("…")]`) | unnamed component |
|---|---|---|
| entity from `Create()` | recorded, snapshotted | stays in the process |
| entity from `CreateLocal()` | stays in the process | stays in the process |

**Component values.** Components are structs and may contain references. A *named* component must behave like a
value, because old and new values are kept by copying the struct: reference only immutable objects (`string`),
and refer to other entities by `StableId`, never by `Entity`. An unnamed component may reference anything.

**`ref` writes are invisible.** `Get<T>` and view rows return references into the pool's array. Writing through
one is a plain memory write: no signal, no change record. Undo, saving and other peers only see changes made
with `Set`, `Patch` or `MarkChanged`. A `ref` stays valid until the next add or remove on that pool.

**Signals.** All are raised after the change, so a handler sees a consistent registry.

| Signal | Raised |
|---|---|
| `Registry.EntityCreated(entity)` | after the entity exists and has its stable id |
| `Pool<T>.Added(entity, in value)` | after the component is stored |
| `Pool<T>.Changed(entity, in old, in new)` | after `Set` on an existing component, `Patch`, `MarkChanged` |
| `Pool<T>.Removed(entity, in old)` | after the component is gone |
| `Registry.EntityDestroyed(entity, stableId)` | after all its components were removed and the handle is dead |
| `Registry.ChangeEmitted(in change)` | for each of the above that concerns shared data, just before the typed signal |

`Destroy` removes the components in the order this registry first used each type, raising `Removed` for each,
then raises `EntityDestroyed`. While that happens the entity can still be read but cannot gain components.
`Set` always reports a change; it does not compare old and new.

**Views.** A view walks its smallest included pool from newest to oldest entry. The order therefore depends on
pool sizes and on earlier removals. While a `foreach` over a view runs, the pools of the requested types are
frozen:

- allowed: write through the row's refs; `Set`/`Patch` a component that exists
- allowed: remove any component from the current entity; destroy the current entity
- allowed: add or remove components of types the view does not request (excluded types included), on any entity
- allowed: create entities
- refused with `InvalidOperationException`: add a requested type to any entity; remove a requested type from
  another entity; destroy another entity that has a requested type

Collect the entities in a list and make refused changes after the loop. The freeze ends with the loop, also on
`break` and on an exception.

**Stable names.** A name comes from `[Component("name")]` or `ComponentTypes.Register<T>("name")`, and must be
unique in the process. Type to name needs no setup. Name to type (loading, applying) needs the catalogue to have
seen the type: call `ComponentTypes.RegisterAssembly(assembly)` for every module DLL that is loaded.

**Applying changes.** `Apply` treats component changes as "make the value this": added and changed both set the
new value, and removing an absent component succeeds. `TryApply` reports `EntityNotFound`,
`EntityAlreadyExists` or `UnknownComponentType` instead of throwing. Applying raises the same signals and change
records as a direct edit. Two peers that change the *same* component at the same time need an ordering rule
that this code does not provide.

**Snapshots.** Sorted by stable id, then type name, so equal content gives equal snapshots. `Load` validates
first and adds nothing when the snapshot names an unknown type or an entity that already exists.

## Not included

Groups, a reflection/meta system, a scheduler, sparse-array paging, serialisation of component values to bytes,
persistence, networking.
