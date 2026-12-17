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

Reference the `IrisUI` package from your plugin (`dotnet add package IrisUI`), and DisplayKit like the other game
assemblies: neither the package nor the releases ship it. On the server, put `Iris.dll` from a release (see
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
dotnet run --project tools/Iris.Editor -- src/MyPlugin
```

- **Toolbar**: the **File** menu (New, Open, Open project, Save, Export all views), `+ Box` (Ctrl+B) and `+ Text` (Ctrl+T), undo and redo,
  **Export C#**, and the **?** menu (tutorial, language). Element actions (duplicate, delete, reorder, nest,
  convert to %) are in the right-click menu and on the shortcuts.
- **Project** (Ctrl+Shift+O): pick a plugin folder, the one holding its `.csproj` (or any folder below it). The left
  panel then lists every `.iris.json` of the project, grouped by folder; click one to switch to it. Opening a view
  also opens its project. As in C#, a view's namespace follows its folder: a new view is saved without asking in the
  folder of its namespace, `<RootNamespace>.Views.Hud` as `Views/Hud/<Class>.iris.json`. It takes the namespace of the
  open view's folder, or `<RootNamespace>.Views`; change it on the Screen to save it elsewhere. **Export all views** (Ctrl+Shift+E) exports each view next to its `.iris.json`; views with problems are
  listed and skipped.
- **Elements** (left): the tree of the view. The Screen is the DisplayKit canvas; reorder with Alt+Up/Down, nest
  with Alt+Right/Left. `{ }` marks an element exposed as a field.
- **Preview** (center): the view drawn over a graduated grid (by default, rulers in layout pixels) or in-game screenshots (with or without the vanilla HUD), with the same flexbox rules as UI Toolkit. Click an
  element to select it, switch the resolution to check anchoring. **Code**, next to **Preview**, shows what is exported. Texts accept Unity rich text tags
  (`<b>`, `<color=#FF0000>`, `<size=24>`...): the game parses them and the preview draws them.
- **Inspector** (right): every DisplayKit style of the selection, grouped by Layout, Placement, Size, Margin,
  Padding, Appearance and Text; rarely needed ones (grow, shrink, min width, opacity, rotation, outline...) are folded under **More
  options**. Select the Screen to name the generated class and its namespace. Hover a field for its explanation;
  invalid values are outlined in red and explained in the status bar.
- Mouse: in the preview, drag an element to move it (a layout child changes place among its siblings, an absolute
  one moves freely), drag the handles to resize, Esc cancels. Edges and centers stick to the parent, the screen and the other
  elements (the catching line shows in pink); untick **Snap** to turn it off or hold Ctrl for a moment, tick
  **Guides** to see and snap to a 10% grid, and hold Shift to step by 8 px or 1%. Drag elements in the tree to
  reorder them or drop them into a box. Right-click anywhere for actions such as **Place freely**, double-click a
  text to edit it, and drag a numeric field's label left or right to change its value.
- Scaling: DisplayKit's panel scales with the screen (UI Toolkit *Scale With Screen Size*, 1920 x 1080 reference,
  matching the width). The layout is always 1920 units wide and as tall as the aspect ratio gives (1080 at 16:9, 1200
  at 16:10, 810 at 21:9), whatever the resolution or the Windows display scaling. Pixel values, texts included, take
  the same share of the width on every screen; place by edges or in percent for the height. Pick a **Resolution** to
  preview a player's screen (it starts on this PC's main screen); the status bar shows the factor and the layout size.
- Texts: the game's default theme gives every text a margin (4 top and right, 2 bottom and left), a padding (4 top
  and bottom, 2 right, 1 left), no wrapping and no shrinking, with a 14 px dark font unless set. The preview applies
  them and the inspector shows them as placeholders; set a value to replace one.
- Fonts: the preview draws with the game's own fonts (NotInter by default, Liberation Sans, Roboto, Roboto Mono),
  embedded in `tools/Iris.Editor/Fonts` with their licenses. DisplayKit sends a font with any text style, so an element
  that sets a text style without a font gets the default font, not its parent's. The game reads letter, word and
  paragraph spacing in hundredths of the font size, whatever the unit, and bold adds 7 hundredths after each letter.
- Absolute elements: offsets start at the inside of the parent's border, and their percents, like those of the width
  and height, refer to the parent's padding box. Without an offset, UI Toolkit's layout (Yoga 1.x, read in the game's
  `UnityPlayer.dll`) leaves the element at its margin along the parent's direction, over its border and padding, and
  inside them across it; centered or end alignment and justification place it against the parent's outer border,
  margins ignored. Set offsets to place an element where you mean it.
- Resolution: dragging writes positions and sizes in percent of the parent, pinned to the nearest edge, and new
  boxes start in percent, so a view keeps its place and proportions on every screen. **Convert to %** (right-click) turns the remaining pixel positions, sizes, margins and paddings of the selection and its children
  into percents, from the layout at the previewed resolution; select the Screen to convert the whole view. Text
  sizes, border widths and corner radii stay in pixels, and so do sizes, margins and paddings inside a box that
  sizes itself to its content: UI Toolkit cannot resolve a percent there. A width and a height in percent follow the
  screen separately, so the shape changes with the aspect ratio: keep a part that must keep its shape, such as an
  icon or a circle, in pixels, and place it in percent.
- Undo and redo with Ctrl+Z and Ctrl+Y, save with Ctrl+S.
- Language: English, French or Spanish, picked in the **?** menu and remembered in
  `%APPDATA%\Iris.Editor\settings.json` (the system language by default). The generated code stays in English.
- Tutorial: a short tour of the window on first launch. Skip or finish it once and it stays closed; the **?** menu
  replays it.

A view is saved as `<Class>.iris.json`. Keep it next to the plugin's code: **Export C#** (Ctrl+E) writes, in the same
folder, two halves of a partial class:

- `<Class>.g.cs`: the layout, rebuilt in `Build`. Overwritten on every export: never edit it.
- `<Class>.cs`: your code (`OnUpdate`, `IsVisibleTo`, ...). Created once, never overwritten.

Tick **Expose as field** on an element to get a typed `_name` field (`DisplayText` or `DisplayElement`) and update it
from your half. `partial void OnBuilt()` runs at the end of `Build`.

The plugin does not need Iris to use the editor. Set **Base** to **DisplayKit** on the Screen, under **Generated
code**, and the export becomes a plain class with no `using Iris;`: `public DisplayCanvas Create()` builds a new
canvas with the layout, sets the fields, calls `OnBuilt()` and returns it unspawned; spawn, show and hide it yourself.
The default, **Iris**, is not written to the `.iris.json`. Changing the base never rewrites an existing `<Class>.cs`:
remove its `IrisElement` overrides by hand when moving to DisplayKit.

Keep the split strict: the `.iris.json` holds the whole layout and every visual style, so the editor shows exactly
what the game builds, and `<Class>.cs` holds only behavior (updates, visibility, public methods). Runtime state, such
as an element hidden until an event shows it, is the only visual change that belongs in `<Class>.cs`.

To regenerate without opening the editor, for example in a script:

```
dotnet run --project tools/Iris.Editor -- --export src/MyPlugin/Views/MyView.iris.json
```

Pass the project folder instead of a view to export every view of the project; the exit code is 1 if one fails.

To run **Convert to %** on a whole saved view, then save and export it:

```
dotnet run --project tools/Iris.Editor -- --to-percent src/MyPlugin/Views/MyView.iris.json
```

The conversion reads the layout of the preview at 1920 x 1080, so the editor window opens for the time it takes.

To multiply every pixel value of a view (sizes, offsets, margins, paddings, font sizes, borders, letter spacing,
translations, shadows), then save and export it:

```
dotnet run --project tools/Iris.Editor -- --scale-px 1.5 src/MyPlugin/Views/MyView.iris.json
```

Pass a folder to convert every `.iris.json` under it. Percents, `auto` and unitless values are kept. Results are
rounded to whole pixels (at least 1 for a value that was not 0) so lines and edges stay sharp; text spacings keep
their decimals. A text that sets no font size gets the theme's 14 scaled. Run it once: a second run scales again. A
view that fails validation is left untouched and the exit code is 1.

Views drawn for the previous panel (Constant Physical Size) at a display scaling of 150% convert with a factor of 1.5.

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

## Releases

Each [GitHub release](../../releases) ships:

- `Iris.dll`, the plugin for servers;
- `IrisUI.<version>.nupkg`, also on nuget.org;
- `iris-editor-<version>-<platform>`, the self-contained editor for `win-x64`, `win-arm64`, `linux-x64`,
  `linux-arm64`, `osx-x64` and `osx-arm64`;
- `SHA256SUMS.txt`.

## License

MIT, see [LICENSE](LICENSE).
