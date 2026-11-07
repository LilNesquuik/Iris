using System;
using Iris.Example.Views;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Loader.Features.Plugins;
using PlayerRoles;

namespace Iris.Example;

/// <summary>
/// Sample plugin showing the four kinds of Iris elements: a default per-player HUD, a global element, a global
/// element filtered by team, and a short-lived per-player element added from an event.
/// </summary>
public sealed class ExamplePlugin : Plugin
{
    /// <inheritdoc/>
    public override string Name => "Iris.Example";

    /// <inheritdoc/>
    public override string Description => "Sample views built with Iris";

    /// <inheritdoc/>
    public override string Author => "LilNesquuik";

    /// <inheritdoc/>
    public override Version RequiredApiVersion => LabApiProperties.CurrentVersion;

    /// <inheritdoc/>
    public override void Enable()
    {
        IrisCollection.AddDefault<PlayerHud>();
        IrisCollection.Global.Add(new RoundInfo());
        IrisCollection.Global.Add(new ScpTracker());

        PlayerEvents.ChangedRole += OnChangedRole;
    }

    /// <inheritdoc/>
    public override void Disable()
    {
        PlayerEvents.ChangedRole -= OnChangedRole;

        IrisCollection.RemoveDefault<PlayerHud>();
        IrisCollection.RemoveFromAll<RoundInfo>();
        IrisCollection.RemoveFromAll<ScpTracker>();
        IrisCollection.RemoveFromAll<RoleToast>();
    }

    private static void OnChangedRole(PlayerChangedRoleEventArgs ev)
    {
        IrisCollection collection = IrisCollection.Get(ev.Player);
        collection.Remove<RoleToast>();

        if (ev.NewRole.RoleTypeId is not (RoleTypeId.Spectator or RoleTypeId.None))
            collection.Add(new RoleToast($"You are now {ev.NewRole.RoleName}"));
    }
}
