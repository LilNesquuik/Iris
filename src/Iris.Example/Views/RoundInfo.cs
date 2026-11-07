using DisplayKit.Elements;
using LabApi.Features.Wrappers;
using UnityEngine.UIElements;

namespace Iris.Example.Views;

/// <summary>
/// Round timer centered at the top of the screen. Global element: every player sees it, late joiners included.
/// </summary>
public sealed class RoundInfo : IrisElement
{
    private DisplayText _label = null!;
    private int _seconds = int.MinValue;

    /// <inheritdoc/>
    protected override void Build(DisplayCanvas canvas)
    {
        canvas.Align.AlignItems = Align.Center;

        DisplayElement panel = ViewStyle.AddPanel(canvas);
        panel.Spacing.MarginTop = 16;

        _label = ViewStyle.AddLabel(panel, 20);
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        int seconds = Round.IsRoundStarted ? (int)Round.Duration.TotalSeconds : -1;
        if (seconds == _seconds)
            return;

        _seconds = seconds;
        _label.Content = seconds < 0 ? "Waiting for players" : $"Round {seconds / 60:00}:{seconds % 60:00}";
    }
}
