# Iris

Lightweight UI framework for SCP: Secret Laboratory LabAPI plugins, built on DisplayKit.

Iris answers one question: **who sees which canvas, and when**. Each element owns one `DisplayCanvas`. Iris spawns,
shows and hides that canvas per player, follows spectators, ticks elements every frame and cleans up when players
leave. Layout and styling stay pure DisplayKit.

## Concepts

| Type | Role |
|------|------|
| `IrisElement` | Abstract base of a UI element. Override `Build` to fill the canvas. |
| `IrisCollection` | Elements of one player (`IrisCollection.Get(player)`) or of everyone (`IrisCollection.Global`). Also holds the default elements created for every player. |
| `IrisPlugin` | The LabAPI plugin. Internal plumbing only: you never call it. |

### Who sees an element

| Collection | Shown to |
|------------|----------|
| Player collection | The owner, and every player spectating the owner. |
| `Global` | Every player, late joiners included. |

Then, in both cases:

- `IsVisible` (`Show`, `Hide`, `SetVisible`) hides the element from everyone when false.
- `IsVisibleTo(viewer)` filters the remaining viewers.
- While spectating, a player sees the elements of their target instead of their own, unless an element overrides
  `IsVisibleWhileSpectating` to `true`.
- Only authenticated real players view canvases. The host, NPCs and players still joining are skipped as viewers, but an NPC can still own elements, which
  its spectators see.

Visibility is re-evaluated automatically when a player joins, changes role or changes spectated target. Call
`Refresh()` when other data read by `IsVisibleTo` changes.

## Quick start

Reference `Iris.dll` and `DisplayKit.LabApi.dll` from your plugin. Iris loads with `LoadPriority.High`, so it is
enabled before plugins with a lower priority.

### A per-player element

```csharp
using DisplayKit.Elements;
using Iris;

public sealed class RoundTimer : IrisElement
{
    private DisplayText _text = null!;

    protected override void Build(DisplayCanvas canvas)
    {
        _text = canvas.AddText("00:00");
    }

    protected override void OnUpdate()
    {
        // Runs every frame: only write when the value changes.
    }
}
```

Create it for every player, now and on join:

```csharp
public override void Enable()
{
    IrisCollection.AddDefault<RoundTimer>();
}

public override void Disable()
{
    IrisCollection.RemoveDefault<RoundTimer>();
}
```

Or for one player only, for example on spawn:

```csharp
RoundTimer timer = IrisCollection.Get(player).GetOrAdd<RoundTimer>();
timer.Hide();
```

### A global element filtered by team

```csharp
public sealed class FoundationNotice : IrisElement
{
    protected override void Build(DisplayCanvas canvas)
    {
        canvas.AddText("Containment breach");
    }

    public override bool IsVisibleTo(Player viewer) => viewer.Team == Team.FoundationForces;
}

IrisCollection.Global.Add(new FoundationNotice());
```

Since a role change re-evaluates visibility, this element follows team changes without any extra code.

### Elements with constructor arguments

```csharp
IrisCollection.AddDefault(() => new Banner("Welcome"));

Banner banner = IrisCollection.Get(player).GetOrAdd(() => new Banner("Welcome"));
```

## Sample plugin

`src/Iris.Example` is a complete plugin with one view per kind of element:

| View | Kind | Shows |
|------|------|-------|
| `PlayerHud` | Default per-player | Health bar, followed by spectators. Hidden while the owner is dead. |
| `RoundInfo` | Global | Round timer, updated once per second of round time. |
| `ScpTracker` | Global, filtered by team | Living SCP count, for SCPs only, recounted once per second. |
| `RoleToast` | Per-player, from an event | Role message on spawn that fades out and removes itself. |

`ViewStyle` holds the shared colors and the panel and label helpers.

## API

### `IrisCollection`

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

### `IrisElement`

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

Exceptions thrown by `OnUpdate`, `OnDestroyed`, `IsVisibleTo` and default factories are logged and isolated: they never
break other elements or the event that triggered them. An exception in `Build` destroys the canvas and propagates to
the caller of `Add`.

## Performance

- Spectator routing is checked before `IsVisibleTo`, so the user filter only runs for real candidates.
- A viewer is spawned only when first shown, then toggled with show and hide messages. No message is sent when the
  state does not change.
- The per-frame loop is a single pass over a list, with no allocation, compacting destroyed elements in place.
- Lookups (`TryGet`, `GetAll`, `Remove<T>`) are linear scans: collections hold a handful of elements, which is faster
  than any keyed structure at that size.
- `OnUpdate` runs every frame: cache the DisplayKit elements in `Build` and only write values that changed.

## Threading

Everything runs on the Unity main thread. Do not call Iris from tasks or other threads.

## Building

```
dotnet build src/Iris/Iris.csproj -c Release -p:CustomBeforeMicrosoftCommonProps=C:\Coding\C#\Pro\MSBuild.props
```

DisplayKit is a git submodule in `external/DisplayKit`. Clone with `git clone --recursive`, or run
`git submodule update --init` after a plain clone.
