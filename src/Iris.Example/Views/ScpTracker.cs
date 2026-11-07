using DisplayKit.Elements;
using LabApi.Features.Wrappers;
using PlayerRoles;
using UnityEngine;

namespace Iris.Example.Views;

/// <summary>
/// Number of living SCPs in the top-right corner. Global element filtered by team: only SCPs see it. Iris
/// re-evaluates <see cref="IsVisibleTo"/> on every role change, so it follows team changes on its own.
/// </summary>
public sealed class ScpTracker : IrisElement
{
    private const float Interval = 1f;

    private DisplayText _label = null!;
    private float _nextUpdate;
    private int _count = -1;

    /// <inheritdoc/>
    public override bool IsVisibleTo(Player viewer) => viewer.Team == Team.SCPs;

    /// <inheritdoc/>
    protected override void Build(DisplayCanvas canvas)
    {
        ViewStyle.FillScreen(canvas);
        DisplayElement panel = ViewStyle.AddPanel(canvas, top: 16, right: 24);
        panel.Border.Color = ViewStyle.Scp;
        panel.Border.Width = 2;

        _label = ViewStyle.AddLabel(panel, 18);
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        // Counting walks every player: once per second is plenty.
        if (Time.time < _nextUpdate)
            return;

        _nextUpdate = Time.time + Interval;

        int count = 0;
        foreach (Player player in Player.Dictionary.Values)
        {
            if (player.Team == Team.SCPs)
                count++;
        }

        if (count == _count)
            return;

        _count = count;
        _label.Content = $"SCPs alive: {count}";
    }
}
