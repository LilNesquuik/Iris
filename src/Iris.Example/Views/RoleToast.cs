using DisplayKit.Elements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Iris.Example.Views;

/// <summary>
/// Message shown in the upper third of the screen, fading out then removing itself. Short-lived per-player element,
/// added from an event with a constructor argument.
/// </summary>
public sealed class RoleToast : IrisElement
{
    private const float Duration = 4f;
    private const float FadeDuration = 0.5f;

    private readonly string _message;
    private DisplayElement _panel = null!;
    private float _endTime;

    /// <summary>
    /// Creates a toast showing <paramref name="message"/>.
    /// </summary>
    public RoleToast(string message)
    {
        _message = message;
    }

    /// <summary>
    /// Above the other sample views.
    /// </summary>
    public override int? SortOrder => 10;

    /// <inheritdoc/>
    protected override void Build(DisplayCanvas canvas)
    {
        _endTime = Time.time + Duration;

        canvas.Align.AlignItems = Align.Center;

        _panel = ViewStyle.AddPanel(canvas);
        _panel.Spacing.MarginTop = Length.Percent(30);

        DisplayText label = ViewStyle.AddLabel(_panel, 26, _message);
        label.Text.FontStyle = FontStyle.Bold;
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        float remaining = _endTime - Time.time;

        if (remaining <= 0f)
        {
            IrisCollection.Get(Owner!).Remove(this);
            return;
        }

        if (remaining < FadeDuration)
            _panel.Display.Opacity = remaining / FadeDuration;
    }
}
