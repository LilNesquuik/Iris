# Iris.Editor

[Back to the README](../README.md)

`tools/Iris.Editor` is a desktop editor (Avalonia) to design views visually and export them as C#.

```bash
dotnet run --project tools/Iris.Editor
dotnet run --project tools/Iris.Editor -- src/MyPlugin/Views/MyView.iris.json
dotnet run --project tools/Iris.Editor -- src/MyPlugin
```

## Interface

| Area | What it does |
|------|--------------|
| Toolbar | The **File** menu (New, Open, Open project, Save, Export all views), `+ Box` (Ctrl+B), `+ Text` (Ctrl+T), undo and redo, **Export C#** and the **?** menu (tutorial, language). Element actions (duplicate, delete, reorder, nest, convert to %) are in the right-click menu and on the shortcuts. |
| Elements (left) | The tree of the view. The Screen is the DisplayKit canvas. `{ }` marks an element exposed as a field. |
| Preview (center) | The view drawn over a graduated grid (by default, rulers in layout pixels) or in-game screenshots, with or without the vanilla HUD. Same flexbox rules as UI Toolkit. The **Code** tab, next to **Preview**, shows what is exported. |
| Inspector (right) | Every DisplayKit style of the selection, grouped by Layout, Placement, Size, Margin, Padding, Appearance and Text. Rarely needed ones (grow, shrink, min width, opacity, rotation, outline...) are folded under **More options**. Hover a field for its explanation. Invalid values are outlined in red and explained in the status bar. |

Select the Screen to name the generated class and its namespace, and to pick its base (see
[Plain DisplayKit](#plain-displaykit)).

Texts accept Unity rich text tags (`<b>`, `<color=#FF0000>`, `<size=24>`...). The game parses them and the preview
draws them.

### Projects

Pick a plugin folder with Ctrl+Shift+O: the one holding its `.csproj`, or any folder below it. The left panel then
lists every `.iris.json` of the project, grouped by folder. Click one to switch to it. Opening a view also opens its
project.

As in C#, a view's namespace follows its folder. A new view is saved without asking in the folder of its namespace:
`<RootNamespace>.Views.Hud` is saved as `Views/Hud/<Class>.iris.json`. It takes the namespace of the open view's
folder, or `<RootNamespace>.Views`. Change it on the Screen to save it elsewhere.

**Export all views** (Ctrl+Shift+E) exports each view next to its `.iris.json`. Views with problems are listed and
skipped.

### Language and tutorial

English, French or Spanish, picked in the **?** menu and remembered in `%APPDATA%\Iris.Editor\settings.json` (the
system language by default). The generated code stays in English.

A short tour of the window runs on first launch. Skip or finish it once and it stays closed. The **?** menu replays
it.

## Mouse and shortcuts

| Action | How |
|--------|-----|
| Move an element | Drag it in the preview. A layout child changes place among its siblings, an absolute one moves freely. |
| Resize | Drag the handles. |
| Cancel a drag | Esc |
| Snapping | Edges and centers stick to the parent, the screen and the other elements (the catching line shows in pink). Untick **Snap** to turn it off, or hold Ctrl for a moment. |
| Grid | Tick **Guides** to see and snap to a 10% grid. Hold Shift to step by 8 px or 1%. |
| Reorder or nest in the tree | Drag elements in the tree, or drop them into a box. Alt+Up and Alt+Down reorder, Alt+Right and Alt+Left nest. |
| Free placement | Right-click anywhere for actions such as **Place freely**. |
| Edit a text | Double-click it. |
| Change a number | Drag a numeric field's label left or right. |
| Save / Export C# / Export all views | Ctrl+S / Ctrl+E / Ctrl+Shift+E |
| Undo / Redo | Ctrl+Z / Ctrl+Y |

## Exported code

A view is saved as `<Class>.iris.json`. Keep it next to the plugin's code. **Export C#** (Ctrl+E) writes, in the
same folder, two halves of a partial class:

- `<Class>.g.cs`: the layout, rebuilt in `Build`. Overwritten on every export, never edit it.
- `<Class>.cs`: your code (`OnUpdate`, `IsVisibleTo`...). Created once, never overwritten.

Tick **Expose as field** on an element to get a typed `_name` field (`DisplayText` or `DisplayElement`) and update it
from your half. `partial void OnBuilt()` runs at the end of `Build`.

Keep the split strict. The `.iris.json` holds the whole layout and every visual style, so the editor shows exactly
what the game builds. `<Class>.cs` holds only behavior (updates, visibility, public methods). Runtime state, such as
an element hidden until an event shows it, is the only visual change that belongs in `<Class>.cs`.

`src/Iris.Example/Views/DayCycle.iris.json` and `ServerBrand.iris.json` are complete examples.

### Plain DisplayKit

The plugin does not need Iris to use the editor. Set **Base** to **DisplayKit** on the Screen, under **Generated
code**, and the export becomes a plain class with no `using Iris;`: `public DisplayCanvas Create()` builds a new
canvas with the layout, sets the fields, calls `OnBuilt()` and returns it unspawned. Spawn, show and hide it yourself.
The default, **Iris**, is not written to the `.iris.json`. Changing the base never rewrites an existing `<Class>.cs`:
remove its `IrisElement` overrides by hand when moving to DisplayKit.

## Matching the game

### Scaling

DisplayKit's panel scales with the screen (UI Toolkit *Scale With Screen Size*, 1920 x 1080 reference, matching the
width). The layout is always 1920 units wide and as tall as the aspect ratio gives (1080 at 16:9, 1200 at 16:10, 810
at 21:9), whatever the resolution or the Windows display scaling. Pixel values, texts included, take the same share
of the width on every screen. Place by edges or in percent for the height.

Pick a **Resolution** to preview a player's screen. It starts on this PC's main screen. The status bar shows the
factor and the layout size.

### Percents

Dragging writes positions and sizes in percent of the parent, pinned to the nearest edge, and new boxes start in
percent, so a view keeps its place and proportions on every screen.

**Convert to %** (right-click) turns the remaining pixel positions, sizes, margins and paddings of the selection and
its children into percents, from the layout at the previewed resolution. Select the Screen to convert the whole view.

- Text sizes, border widths and corner radii stay in pixels.
- So do sizes, margins and paddings inside a box that sizes itself to its content: UI Toolkit cannot resolve a
  percent there.
- A width and a height in percent follow the screen separately, so the shape changes with the aspect ratio. Keep a
  part that must keep its shape, such as an icon or a circle, in pixels, and place it in percent.

### Texts and fonts

The game's default theme gives every text a margin (4 top and right, 2 bottom and left), a padding (4 top and
bottom, 2 right, 1 left), no wrapping and no shrinking, with a 14 px dark font unless set. The preview applies them
and the inspector shows them as placeholders. Set a value to replace one.

The preview draws with the game's own fonts (NotInter by default, Liberation Sans, Roboto, Roboto Mono), embedded in
`tools/Iris.Editor/Fonts` with their licenses.

- DisplayKit sends a font with any text style, so an element that sets a text style without a font gets the default
  font, not its parent's.
- The game reads letter, word and paragraph spacing in hundredths of the font size, whatever the unit, and bold adds
  7 hundredths after each letter.

### Absolute elements

Offsets start at the inside of the parent's border. Their percents, like those of the width and height, refer to the
parent's padding box.

Without an offset, UI Toolkit's layout (Yoga 1.x, read in the game's `UnityPlayer.dll`) leaves the element at its
margin along the parent's direction, over its border and padding, and inside them across it. Centered or end
alignment and justification place it against the parent's outer border, margins ignored. Set offsets to place an
element where you mean it.

## Command line

Run the editor with one of these options to work without opening it, for example in a script.

| Command | Effect |
|---------|--------|
| `--export <view or folder>` | Regenerate the C#. Pass the project folder to export every view. The exit code is 1 if one fails. |
| `--to-percent <view>` | Run **Convert to %** on a whole saved view, then save and export it. It reads the layout of the preview at 1920 x 1080, so the editor window opens for the time it takes. |
| `--scale-px <factor> <view or folder>` | Multiply every pixel value of a view, then save and export it. |

```bash
dotnet run --project tools/Iris.Editor -- --export src/MyPlugin/Views/MyView.iris.json
dotnet run --project tools/Iris.Editor -- --to-percent src/MyPlugin/Views/MyView.iris.json
dotnet run --project tools/Iris.Editor -- --scale-px 1.5 src/MyPlugin/Views/MyView.iris.json
```

About `--scale-px`:

- It scales sizes, offsets, margins, paddings, font sizes, borders, letter spacing, translations and shadows.
- Pass a folder to convert every `.iris.json` under it.
- Percents, `auto` and unitless values are kept.
- Results are rounded to whole pixels (at least 1 for a value that was not 0) so lines and edges stay sharp. Text
  spacings keep their decimals.
- A text that sets no font size gets the theme's 14 scaled.
- Run it once: a second run scales again.
- A view that fails validation is left untouched and the exit code is 1.

Views drawn for the previous panel (Constant Physical Size) at a display scaling of 150% convert with a factor of
1.5.
