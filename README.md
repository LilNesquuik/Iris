<div align="center">

# Iris

**Who sees which canvas, and when.**
UI for SCP: Secret Laboratory LabAPI plugins, built on DisplayKit.

[![NuGet](https://img.shields.io/nuget/v/IrisUI?label=nuget)](https://www.nuget.org/packages/IrisUI)
[![Release](https://img.shields.io/github/v/release/LilNesquuik/Iris)](../../releases)
[![License](https://img.shields.io/github/license/LilNesquuik/Iris)](LICENSE)

[Quick start](#quick-start) | [Editor](docs/editor.md) | [API](docs/api.md) | [Releases](#releases)

![Iris.Editor showing a real view](docs/editor.png)

</div>

Each element owns one `DisplayCanvas`. Iris spawns, shows and hides it per player, follows spectators, ticks every
frame and cleans up when players leave. Layout and styling stay pure DisplayKit.

## Who sees an element

| Collection | Shown to |
|------------|----------|
| `IrisCollection.Get(player)` | The owner, and every player spectating the owner. |
| `IrisCollection.Global` | Every player, late joiners included. |

Then, in both cases:

- `IsVisible` (`Show`, `Hide`, `SetVisible`) hides the element from everyone when false.
- `IsVisibleTo(viewer)` filters the remaining viewers.
- While spectating, a player sees the elements of their target instead of their own, unless an element overrides
  `IsVisibleWhileSpectating` to `true`.
- Only authenticated real players view canvases. The host, NPCs and players still joining are skipped as viewers.
  An NPC can still own elements, which its spectators see.

Visibility is re-evaluated when a player joins, changes role or changes spectated target. Call `Refresh()` when
other data read by `IsVisibleTo` changes.

## Install

| Target | How |
|--------|-----|
| Your plugin | `dotnet add package IrisUI`, and reference DisplayKit like the other game assemblies (`Northwood.SCPSL`). Neither the package nor the releases ship it. |
| Server | Put `Iris.dll` from a [release](#releases) in `LabAPI/plugins/global`. It loads with `LoadPriority.High`, so it is enabled before plugins with a lower priority. |
| Editor | Download `iris-editor-<version>-<platform>` from a release, or run `dotnet run --project tools/Iris.Editor`. |

## Quick start

> [!NOTE]
> Everything runs on the Unity main thread. Do not call Iris from tasks or other threads.

A per-player element:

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

Create it for every player, now and on join, or for one player only:

```csharp
// Plugin.Enable
IrisCollection.AddDefault<RoundTimer>();

// Plugin.Disable
IrisCollection.RemoveDefault<RoundTimer>();

// For one player only
IrisCollection.Get(player).GetOrAdd<RoundTimer>().Hide();

// With constructor arguments
IrisCollection.AddDefault(() => new Banner("Welcome"));
```

A global element filtered by team follows role changes without extra code:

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

`src/Iris.Example` is a complete plugin: `ServerBrand` (logo, server name and subtitle) and `DayCycle` (day counter
with a card that fades in for each new day), both designed in the editor.

## Editor

`tools/Iris.Editor` designs views visually and exports them as C#. The layout and every visual style live in the
view file, your code only holds behavior.

| File | Role |
|------|------|
| `<Class>.iris.json` | The whole layout and every visual style. Edit it in the editor. |
| `<Class>.g.cs` | Exported partial class. Overwritten on every export. |
| `<Class>.cs` | Your half: `OnUpdate`, `IsVisibleTo`, public methods. Created once, never overwritten. |

> [!WARNING]
> Never edit `.g.cs`. Keep the split strict so the preview shows exactly what the game builds. The only visual
> change that belongs in `<Class>.cs` is runtime state, such as an element hidden until an event shows it.

The editor also works without Iris: set **Base** to **DisplayKit** on the Screen and the export is a plain class whose
`Create()` returns the DisplayKit canvas, to spawn and show yourself. See
[Plain DisplayKit](docs/editor.md#plain-displaykit).

Full guide: [docs/editor.md](docs/editor.md). Members and lifecycle: [docs/api.md](docs/api.md).

## Releases

Each [GitHub release](../../releases) ships:

- `Iris.dll`, the plugin for servers.
- `IrisUI.<version>.nupkg`, also on nuget.org.
- `iris-editor-<version>-<platform>`, the self-contained editor for `win-x64`, `win-arm64`, `linux-x64`,
  `linux-arm64`, `osx-x64` and `osx-arm64`.
- `SHA256SUMS.txt`.

## License

MIT, see [LICENSE](LICENSE).
