# API

[Back to the README](../README.md)

## IrisCollection

| Member | Description |
|--------|-------------|
| `Global` | Collection shown to everyone. |
| `Get(player)` / `TryGet(player, out collection)` | Collection of a player, created on first use or not. |
| `Owner` | Owning player, null for `Global`. |
| `Elements` | Live elements in insertion order. |
| `Add(element)` | Adds an element. Throws if the instance was already added somewhere. |
| `GetOrAdd<T>()` / `GetOrAdd<T>(factory)` | First `T` (subtypes included), or a new one. |
| `TryGet<T>(out element)` | First `T`, subtypes included. |
| `GetAll<T>(results)` | Appends every `T` to a caller-owned list. |
| `Remove(element)` / `Remove<T>()` | Destroys one element, or every `T`. |
| `AddDefault<T>()` / `AddDefault<T>(factory)` | Creates `T` for connected players and every player who joins. |
| `RemoveDefault<T>()` | Stops creating `T` and destroys every existing `T`. |
| `RemoveFromAll<T>()` | Destroys every `T` in every collection, `Global` included. |

## IrisElement

| Member | Description |
|--------|-------------|
| `Build(canvas)` | Required. Fills the canvas once, before it is sent to anyone. |
| `OnUpdate()` | Called every frame, visible or not. May add or remove elements. |
| `OnDestroyed()` | Called before the canvas is destroyed. |
| `IsVisibleTo(viewer)` | Per-viewer filter. Must stay cheap. |
| `IsVisibleWhileSpectating` | Keep showing the element to its owner while they spectate. |
| `SortOrder` | Canvas sort order, read once on creation. |
| `Show()` / `Hide()` / `SetVisible(bool)` | Global visibility switch. |
| `Refresh()` | Re-evaluates visibility for every potential viewer. |
| `Owner`, `Canvas`, `IsVisible`, `IsDestroyed` | State. |

## Lifecycle

1. `Add` creates the canvas, calls `Build`, spawns it to the allowed viewers and registers the element for updates.
2. Each frame, `OnUpdate` runs on every live element.
3. `Remove`, `RemoveDefault`, `RemoveFromAll` or the owner leaving calls `OnDestroyed`, then destroys the canvas.
4. Disabling Iris destroys every element. Defaults stay registered.

An element instance belongs to one collection. Once destroyed, create a new instance instead of adding it again.

Exceptions thrown by `OnUpdate`, `OnDestroyed`, `IsVisibleTo` and default factories are logged and isolated: they
never break other elements or the event that triggered them. An exception in `Build` destroys the canvas and
propagates to the caller of `Add`.

## Threading

Everything runs on the Unity main thread. Do not call Iris from tasks or other threads.

## Performance

- Spectator routing is checked before `IsVisibleTo`, so the user filter only runs for real candidates.
- A viewer is spawned only when first shown, then toggled with show and hide messages. No message is sent when the
  state does not change.
- The per-frame loop is a single pass over a list, with no allocation, compacting destroyed elements in place.
- Lookups (`TryGet`, `GetAll`, `Remove<T>`) are linear scans: collections hold a handful of elements, which is
  faster than any keyed structure at that size.
- `OnUpdate` runs every frame: cache the DisplayKit elements in `Build` and only write values that changed.
