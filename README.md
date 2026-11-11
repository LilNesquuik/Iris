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

Reference the `IrisUI` package from your plugin (`dotnet add package IrisUI`), and `Northwood.SCPSL`, which holds
DisplayKit, like for any plugin. On the server, put `Iris.dll` from a release (see
[Releases](#releases)) in `LabAPI/plugins/global`. Iris loads with `LoadPriority.High`, so it is enabled before plugins with a lower priority.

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

`src/Iris.Example` is a complete plugin with two global views, both designed in Iris.Editor. Each has its whole
layout in `.iris.json`, exported to `.g.cs`, and only its behavior in the `.cs` half.

| View | Shows |
|------|-------|
| `ServerBrand` | Logo (rotated squares in a ring), server name and subtitle at the top left. |
| `DayCycle` | Day counter at the top center, with a card that fades in and out for each new day (every 5 minutes of round time here). |

## View editor

`tools/Iris.Editor` is a desktop editor (Avalonia) to design views visually and export them as C#.

```
dotnet run --project tools/Iris.Editor
dotnet run --project tools/Iris.Editor -- src/MyPlugin/Views/MyView.iris.json
```

- **Toolbar**: the **File** menu (New, Open, Save), `+ Box` (Ctrl+B) and `+ Text` (Ctrl+T), undo and redo,
  **Export C#**, and the **?** menu (tutorial, language). Element actions (duplicate, delete, reorder, nest,
  convert to %) are in the right-click menu and on the shortcuts.
- **Elements** (left): the tree of the view. The Screen is the DisplayKit canvas; reorder with Alt+Up/Down, nest
  with Alt+Right/Left. `{ }` marks an element exposed as a field.
- **Preview** (center): the view drawn over in-game screenshots (with or without the vanilla HUD), with the same flexbox rules as UI Toolkit. Click an
  element to select it, switch the resolution to check anchoring. **Code**, next to **Preview**, shows what is exported.
- **Inspector** (right): every DisplayKit style the game sends to the client, grouped by Layout, Placement, Size,
  Margin, Padding, Appearance, Border and Text; rarely needed ones (wrapping, grow, shrink, basis, min and max sizes,
  opacity, visibility, shift, rotation, scale, pivot, side colors, spacings, text shadow...) are folded under **More
  options**. Text styles set on a box or the Screen are inherited by the texts inside, as in UI Toolkit. Select the Screen to name the generated class and its namespace. Hover a field for its explanation;
  invalid values are outlined in red and explained in the status bar.
- Mouse: in the preview, drag an element to move it (a layout child changes place among its siblings, an absolute
  one moves freely), drag the handles to resize, Esc cancels. Edges and centers stick to the parent, the screen and the other
  elements (the catching line shows in pink); untick **Snap** to turn it off or hold Ctrl for a moment, tick
  **Guides** to see and snap to a 10% grid, and hold Shift to step by 8 px or 1%. Drag elements in the tree to
  reorder them or drop them into a box. Right-click anywhere for actions such as **Place freely**, double-click a
  text to edit it, and drag a numeric field's label left or right to change its value.
- Scaling: DisplayKit's panel scales the UI with the screen (UI Toolkit *Scale With Screen Size*, 1920 x 1080
  reference, matching the width, as in DisplayKit's Unity preview project), so pixel values, texts included, keep
  their proportions on every resolution. The preview applies the same scale and shows the factor in the status
  bar; the constants live at the top of `MainWindow.cs` if the game ships other panel settings.
- Resolution: dragging writes positions and sizes in percent of the parent, pinned to the nearest edge, and new
  boxes start in percent, so a view keeps its place and proportions on every screen. **Convert to %** (right-click) turns the remaining pixel positions, sizes, margins and paddings of the selection and its children
  into percents, from the layout at the previewed resolution; select the Screen to convert the whole view. Text
  sizes, border widths and corner radii stay in pixels, and so do sizes inside a box that sizes itself to its
  content: UI Toolkit cannot resolve a percent there.
- Undo and redo with Ctrl+Z and Ctrl+Y, save with Ctrl+S.
- Language: English, French or Spanish, picked in the **?** menu and remembered in
  `%APPDATA%\Iris.Editor\settings.json` (the system language by default). Texts live in
  `tools/Iris.Editor/Resources/Strings.resx` and its `.fr` and `.es` translations, read through the typed `Strings`
  class in `Resources/Strings.Designer.cs` (regenerated by the IDE when the neutral `.resx` changes). The generated
  code stays in English.
- Tutorial: a short tour of the window on first launch. Skip or finish it once and it stays closed; the **?** menu
  replays it.

A view is saved as `<Class>.iris.json`. Keep it next to the plugin's code: **Export C#** (Ctrl+E) writes, in the same
folder, two halves of a partial class:

- `<Class>.g.cs`: the layout, rebuilt in `Build`. Overwritten on every export: never edit it.
- `<Class>.cs`: your code (`OnUpdate`, `IsVisibleTo`, ...). Created once, never overwritten.

Tick **Expose as field** on an element to get a typed `_name` field (`DisplayText` or `DisplayElement`) and update it
from your half. `partial void OnBuilt()` runs at the end of `Build`.

Keep the split strict: the `.iris.json` holds the whole layout and every visual style, so the editor shows exactly
what the game builds, and `<Class>.cs` holds only behavior (updates, visibility, public methods). Runtime state, such
as an element hidden until an event shows it, is the only visual change that belongs in `<Class>.cs`.

To regenerate without opening the editor, for example in a script:

```
dotnet run --project tools/Iris.Editor -- --export src/MyPlugin/Views/MyView.iris.json
```

`src/Iris.Example/Views/DayCycle.iris.json` and `ServerBrand.iris.json` are complete examples.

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
| `OnViewerReady(viewer)` | Called when a viewer's client has built the canvas, right before it is shown to them. Set again the state changed at runtime. |
| `IsVisibleTo(viewer)` | Per-viewer filter. Must stay cheap. |
| `IsVisibleWhileSpectating` | Keep showing the element to its owner while they spectate. |
| `SortOrder` | Canvas sort order, read once on creation. The current game client ignores it. |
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

## DisplayKit limits

What the game's DisplayKit does, and how Iris and its views deal with it:

- A canvas is sent to a viewer as it is when they are spawned. Changes made while their client builds it never reach
  them: `OnViewerReady` is the place to set them again (see `DayCycle`).
- Elements added once the canvas is spawned are not sent: add every child in `Build`, hide the optional ones.
- Setting a text to `""` after the canvas is spawned breaks the update message. Use `null` for an empty text.
- `SortOrder` is sent but not applied by the client.
- `Text.OutlineWidth` is never sent, so the editor offers `Text.TextShadow` instead.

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
dotnet build Iris.slnx -c Release
```

The game assemblies are read from `SL_REFERENCES`, else `EXILED_REFERENCES`, else the dedicated server installed by
Steam (`Directory.Build.props`). The SDK is pinned to .NET 10 by `global.json`.

DisplayKit comes with the game, in `Northwood.SCPSL`.

## Releases

Two workflows in `.github/workflows`:

- `build.yml`, on every push to `main` and every pull request: builds the plugins and the package on Windows, builds
  Iris.Editor on Linux, and fails when an exported view (`.g.cs`) no longer matches its `.iris.json`.
- `release.yml`, on a `v1.2.3` tag push, or run by hand with a version: builds and publishes everything, then creates
  the GitHub release (prerelease for `1.2.3-beta.1`) with:
  - `Iris.dll`, the plugin for servers;
  - `IrisUI.<version>.nupkg`, also pushed to GitHub Packages and to nuget.org (trusted publishing, no key);
  - `iris-editor-<version>-<platform>`, the self-contained editor for `win-x64`, `win-arm64`, `linux-x64`,
    `linux-arm64`, `osx-x64` and `osx-arm64`;
  - `SHA256SUMS.txt`.

```
git tag v1.0.0
git push origin v1.0.0
```

## License

MIT, see [LICENSE](LICENSE).
