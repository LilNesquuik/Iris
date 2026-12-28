using System;
using System.Collections.Generic;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Attributes;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Features.Wrappers;
using LabApi.Loader.Features.Plugins;
using LabApi.Loader.Features.Plugins.Enums;
using Mirror;

namespace Iris;

/// <summary>
/// Entry point of Iris. Tracks who spectates whom, creates the default elements of joining players, ticks every
/// element each frame and tears everything down on disable.
/// </summary>
public sealed class IrisPlugin : Plugin
{
    // The game raises ChangedSpectator before updating its own synced target, so the target is kept from the event.
    internal static readonly Dictionary<Player, Player> SpectatorTargets = [];

    /// <inheritdoc/>
    public override string Name => "Iris";

    /// <inheritdoc/>
    public override string Description => "Lightweight UI framework built on DisplayKit";

    /// <inheritdoc/>
    public override string Author => "LilNesquuik";

    /// <inheritdoc/>
    public override Version RequiredApiVersion => LabApiProperties.CurrentVersion;

    /// <summary>
    /// High, so Iris is enabled before the plugins that add elements.
    /// </summary>
    public override LoadPriority Priority => LoadPriority.Highest;

    /// <inheritdoc/>
    public override void Enable()
    {
        PlayerEvents.Joined += OnJoined;
        PlayerEvents.Left += OnLeft;
        PlayerEvents.ChangedRole += OnChangedRole;
        PlayerEvents.ChangedSpectator += OnChangedSpectator;
        StaticUnityMethods.OnUpdate += OnUpdate;
    }

    /// <inheritdoc/>
    public override void Disable()
    {
        PlayerEvents.Joined -= OnJoined;
        PlayerEvents.Left -= OnLeft;
        PlayerEvents.ChangedRole -= OnChangedRole;
        PlayerEvents.ChangedSpectator -= OnChangedSpectator;
        StaticUnityMethods.OnUpdate -= OnUpdate;

        IrisCollection.DestroyAll();
        SpectatorTargets.Clear();
    }

    /// <summary>
    /// The player <paramref name="spectator"/> is spectating, or null.
    /// </summary>
    internal static Player? TargetOf(Player spectator)
    {
        return SpectatorTargets.GetValueOrDefault(spectator);
    }

    private static void OnUpdate()
    {
        if (NetworkServer.active)
            IrisElement.UpdateAll();
    }

    private static void OnJoined(PlayerJoinedEventArgs ev)
    {
        IrisElement.ForgetViewer(ev.Player);
        IrisCollection.CreateDefaults(ev.Player);
        IrisElement.RefreshViewer(ev.Player);
    }

    [EventPriority(LoadPriority.Lowest)]
    private static void OnLeft(PlayerLeftEventArgs ev)
    {
        IrisCollection.Destroy(ev.Player);
        SpectatorTargets.Remove(ev.Player);
    }

    [EventPriority(LoadPriority.Lowest)]
    private static void OnChangedRole(PlayerChangedRoleEventArgs ev)
    {
        SpectatorTargets.Remove(ev.Player);
        IrisElement.RefreshViewer(ev.Player);
    }

    private static void OnChangedSpectator(PlayerChangedSpectatorEventArgs ev)
    {
        // Null when the spectator stops following anyone, despite the annotation.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (ev.NewTarget == null)
            SpectatorTargets.Remove(ev.Player);
        else
            SpectatorTargets[ev.Player] = ev.NewTarget;

        IrisElement.RefreshViewer(ev.Player);
    }
}
