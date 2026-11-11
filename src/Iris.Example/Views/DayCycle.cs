using DisplayKit.Elements;
using LabApi.Features.Wrappers;
using UnityEngine;
using UnityEngine.UIElements;

namespace Iris.Example.Views;

/// <summary>
/// Day counter at the top center, framed by two rules, with an announcement card for each new day. Global element.
/// The header stays on the previous day while the card is shown and moves to the announced day once it faded out.
/// In this sample a day lasts <see cref="DayLength"/> seconds of round time.
/// </summary>
public sealed partial class DayCycle
{
    private const float DayLength = 300f;
    private const float FadeInSeconds = 0.28f;
    private const float FadeOutSeconds = 0.4f;
    private const float DefaultHoldSeconds = 4f;

    private static readonly string[] Subtitles =
    [
        "The facility wakes up.",
        "The day shift takes over.",
        "A new rotation begins.",
    ];

    private int _day = 1;
    private int _announcedDay;
    private float _bannerStart;
    private float _holdSeconds;
    private float _opacity;

    /// <summary>
    /// Above <see cref="ServerBrand"/>.
    /// </summary>
    public override int? SortOrder => 60;

    partial void OnBuilt()
    {
        // The card is laid out visible in the editor and starts hidden until the first announcement.
        _banner.Display.Display = DisplayStyle.None;
        _banner.Display.Opacity = 0f;
    }

    /// <summary>
    /// Sets the counter right away, without the announcement card.
    /// </summary>
    public void SetDay(int day)
    {
        _day = day;
        _header.Content = "DAY " + day;
    }

    /// <summary>
    /// Shows the card for <paramref name="day"/>, holds it <paramref name="holdSeconds"/>, then fades it out and moves
    /// the header to that day. Replaces the announcement in progress.
    /// </summary>
    public void Announce(int day, string subtitle, float holdSeconds = DefaultHoldSeconds)
    {
        _announcedDay = day;
        _bannerStart = Time.time;
        _holdSeconds = holdSeconds;
        _bannerDay.Content = "DAY " + day;

        // DisplayKit breaks the update message of an empty string: null shows an empty text.
        _bannerSubtitle.Content = subtitle.Length == 0 ? null : subtitle;
        _banner.Display.Display = DisplayStyle.Flex;
        SetOpacity(0f);
    }

    /// <summary>
    /// Cuts the announcement in progress. The header still moves to the announced day.
    /// </summary>
    public void HideBanner()
    {
        if (_announcedDay == 0)
            return;

        _banner.Display.Display = DisplayStyle.None;
        SetOpacity(0f);
        SetDay(_announcedDay);
        _announcedDay = 0;
    }

    /// <inheritdoc/>
    protected override void OnViewerReady(Player viewer)
    {
        // Sent again for the viewer whose client was building the canvas when they changed.
        Resend(_header);
        Resend(_bannerDay);
        Resend(_bannerSubtitle);
        _banner.Display.Display = _banner.Display.Display;
        _banner.Display.Opacity = _banner.Display.Opacity;
    }

    // Empty texts are sent as null, see Announce.
    private static void Resend(DisplayText text)
    {
        text.Content = text.Content is { Length: > 0 } content ? content : null;
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        int day = Round.IsRoundStarted ? 1 + (int)(Round.Duration.TotalSeconds / DayLength) : 1;

        if (day > (_announcedDay != 0 ? _announcedDay : _day))
            Announce(day, Subtitles[(day - 2) % Subtitles.Length]);
        else if (day < _day && _announcedDay == 0)
            SetDay(day);

        if (_announcedDay == 0)
            return;

        float elapsed = Time.time - _bannerStart;
        float fadeOutStart = FadeInSeconds + _holdSeconds;

        if (elapsed >= fadeOutStart + FadeOutSeconds)
            HideBanner();
        else if (elapsed >= fadeOutStart)
            SetOpacity(1f - (elapsed - fadeOutStart) / FadeOutSeconds);
        else
            SetOpacity(Mathf.Clamp01(elapsed / FadeInSeconds));
    }

    // Every DisplayKit write is sent: skip the frames where the opacity holds.
    private void SetOpacity(float opacity)
    {
        if (Mathf.Approximately(opacity, _opacity))
            return;

        _opacity = opacity;
        _banner.Display.Opacity = opacity;
    }
}
