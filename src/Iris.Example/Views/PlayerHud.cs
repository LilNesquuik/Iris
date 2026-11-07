using DisplayKit.Elements;
using LabApi.Features.Wrappers;
using UnityEngine;
using UnityEngine.UIElements;

namespace Iris.Example.Views;

/// <summary>
/// Health bar in the bottom-left corner. Default per-player element: its owner sees it, and so do their spectators,
/// who then follow the health of the player they watch. Hidden while the owner is dead.
/// </summary>
public sealed class PlayerHud : IrisElement
{
    private DisplayElement _fill = null!;
    private DisplayText _label = null!;
    private int _health = -1;
    private int _maxHealth = -1;
    private bool _isAlive;

    /// <inheritdoc/>
    public override bool IsVisibleTo(Player viewer) => _isAlive;

    /// <inheritdoc/>
    protected override void Build(DisplayCanvas canvas)
    {
        _isAlive = Owner!.IsAlive;

        ViewStyle.FillScreen(canvas);
        DisplayElement panel = ViewStyle.AddPanel(canvas, bottom: 24, left: 24);
        panel.Size.Width = 260;

        _label = ViewStyle.AddLabel(panel, 18);
        _label.Spacing.MarginBottom = 6;

        DisplayElement track = panel.AddElement();
        track.Size.Height = 10;
        track.Background.Color = ViewStyle.Muted;
        track.Border.Radius = 5;

        _fill = track.AddElement();
        _fill.Size.Height = Length.Percent(100);
        _fill.Border.Radius = 5;
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        Player owner = Owner!;

        // IsVisibleTo reads the owner's state, which Iris does not watch: refresh when it changes.
        if (owner.IsAlive != _isAlive)
        {
            _isAlive = owner.IsAlive;
            _health = -1;
            Refresh();
        }

        if (!_isAlive)
            return;

        int health = Mathf.CeilToInt(owner.Health);
        int maxHealth = Mathf.CeilToInt(owner.MaxHealth);

        // Every DisplayKit write is sent, changed or not: only write when the value moved.
        if (health == _health && maxHealth == _maxHealth)
            return;

        _health = health;
        _maxHealth = maxHealth;

        float ratio = maxHealth > 0 ? Mathf.Clamp01((float)health / maxHealth) : 0f;
        _fill.Size.Width = Length.Percent(ratio * 100f);
        _fill.Background.Color = ratio > 0.3f ? ViewStyle.Healthy : ViewStyle.Critical;
        _label.Content = $"{health} / {maxHealth} HP";
    }
}
