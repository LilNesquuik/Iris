using System;
using System.Collections.Generic;
using DisplayKit.Elements;
using DisplayKit.Enums;
using LabApi.Features.Console;
using LabApi.Features.Wrappers;
using Mirror;
using PlayerRoles;

namespace Iris;

/// <summary>
/// A UI element on its own <see cref="DisplayCanvas"/>, added with <see cref="IrisCollection.Add{T}"/> or
/// <see cref="IrisCollection.GetOrAdd{T}()"/>.
/// <para>
/// In a player's collection, <see cref="Audience"/> picks who sees it among that player and those spectating them. In
/// <see cref="IrisCollection.Global"/>, it is shown to everyone.
/// </para>
/// <para>An instance belongs to one collection only and cannot be added again once removed.</para>
/// </summary>
public abstract class IrisElement
{
    private static readonly List<IrisElement> Active = new(16);

    // Connection ids this element is shown to. DisplayKit only tracks whether a viewer is constructed.
    private readonly HashSet<int> _shown = [];

    /// <summary>
    /// The player who owns this element. Null for an element of <see cref="IrisCollection.Global"/>.
    /// </summary>
    public Player? Owner { get; private set; }

    /// <summary>
    /// The canvas holding the element. Styles and text can change at any time: DisplayKit sends the changes on its
    /// own. Children must be added in <see cref="Build"/>: DisplayKit does not send elements added once the canvas is
    /// spawned to a player.
    /// </summary>
    public DisplayCanvas Canvas { get; private set; } = null!;

    /// <summary>
    /// True on creation. False hides the element from everyone, whatever <see cref="Audience"/> says. Changed with
    /// <see cref="Show"/>, <see cref="Hide"/> and <see cref="SetVisible"/>.
    /// </summary>
    public bool IsVisible { get; private set; } = true;

    /// <summary>
    /// True once the element is removed or its owner left. It no longer receives <see cref="OnUpdate"/>.
    /// </summary>
    public bool IsDestroyed { get; private set; }

    /// <summary>
    /// Who sees the element of a player's collection. Re-evaluated when the viewer joins, changes role or spectated
    /// target, and on every <see cref="SetVisible"/>. Call <see cref="Refresh()"/> when the value changes. Must stay
    /// cheap. Ignored for an element of <see cref="IrisCollection.Global"/>.
    /// <para>Example, to keep an element private: <c>IrisAudience.Owner</c>.</para>
    /// </summary>
    public virtual IrisAudience Audience => IrisAudience.Owner | IrisAudience.Overwatch;

    /// <summary>
    /// No longer called.
    /// </summary>
    [Obsolete("IsVisibleWhileSpectating is no longer used and has no effect. Use Audience instead.")]
    public virtual bool IsVisibleWhileSpectating => false;

    /// <summary>
    /// No longer called.
    /// </summary>
    [Obsolete("IsVisibleTo is no longer called and has no effect. Use Audience instead.")]
    public virtual bool IsVisibleTo(Player viewer) => true;

    /// <summary>
    /// Sort order of the canvas, read once on creation. Null lets DisplayKit decide.
    /// </summary>
    public virtual int? SortOrder => null;

    /// <summary>
    /// Builds the canvas content. Called once, before the canvas is sent to anyone.
    /// </summary>
    protected abstract void Build(DisplayCanvas canvas);

    /// <summary>
    /// Called right before the canvas is destroyed, when the element is removed or its owner leaves.
    /// </summary>
    protected virtual void OnDestroyed()
    {
    }

    /// <summary>
    /// Called every frame, visible or not. Can safely add or remove elements.
    /// </summary>
    protected virtual void OnUpdate()
    {
    }

    /// <summary>
    /// Called when the canvas is built on the client of <paramref name="viewer"/>, right before it is shown to them.
    /// DisplayKit sends the canvas as it was when the viewer was spawned, and does not send them the changes made
    /// while their client builds it. Set again here what changes at runtime, such as an element shown by an event.
    /// Every change is sent to all viewers.
    /// </summary>
    protected virtual void OnViewerReady(Player viewer)
    {
    }

    /// <summary>
    /// Shows the element to those who can see it.
    /// </summary>
    public void Show() => SetVisible(true);

    /// <summary>
    /// Hides the element from everyone.
    /// </summary>
    public void Hide() => SetVisible(false);

    /// <summary>
    /// Shows or hides the element for everyone, then re-evaluates <see cref="Audience"/>.
    /// </summary>
    public void SetVisible(bool visible)
    {
        IsVisible = visible;
        Refresh();
    }

    /// <summary>
    /// Re-evaluates who sees the element: its owner and their spectators, or every player for a global element.
    /// </summary>
    public void Refresh()
    {
        if (IsDestroyed)
            return;

        if (Owner == null)
        {
            foreach (Player player in Player.Dictionary.Values)
                Refresh(player);

            return;
        }

        Refresh(Owner);

        foreach (KeyValuePair<Player, Player> pair in IrisPlugin.SpectatorTargets)
        {
            if (pair.Value == Owner)
                Refresh(pair.Key);
        }
    }

    // --- Lifecycle ---

    internal void Initialize(Player? owner)
    {
        if (Canvas != null)
            throw new InvalidOperationException($"{GetType().Name} was already added to a collection");

        Owner = owner;
        Canvas = DisplayCanvas.Create();
        Canvas.SortOrder = SortOrder;

        try
        {
            Build(Canvas);
        }
        catch
        {
            IsDestroyed = true;
            Canvas.Destroy();
            throw;
        }

        // The client builds a canvas hidden and DisplayKit drops visibility changes until it is constructed:
        // OnConstructed shows it once ready, so a viewer hidden in between never sees it.
        Canvas.DefaultVisibility = CanvasVisibility.Hidden;
        Canvas.OnPlayerCanvasConstructed += OnConstructed;

        Refresh();
        Active.Add(this);
    }

    internal void Destroy()
    {
        IsDestroyed = true;

        try
        {
            OnDestroyed();
        }
        catch (Exception exception)
        {
            LogError(nameof(OnDestroyed), exception);
        }

        Canvas.Destroy();
    }

    // Compacts in place: elements added during the loop tick this frame, destroyed ones are dropped.
    internal static void UpdateAll()
    {
        int alive = 0;

        for (int i = 0; i < Active.Count; i++)
        {
            IrisElement element = Active[i];
            if (element.IsDestroyed)
                continue;

            Active[alive++] = element;

            try
            {
                element.OnUpdate();
            }
            catch (Exception exception)
            {
                element.LogError(nameof(OnUpdate), exception);
            }
        }

        Active.RemoveRange(alive, Active.Count - alive);
    }

    internal static void ClearActive()
    {
        Active.Clear();
    }

    // A joining player has a fresh client with no canvas. DisplayKit only drops observers on disconnect, but a fast
    // round restart reloads the scene of ready clients without disconnecting them: their observers would be stale.
    internal static void ForgetViewer(Player viewer)
    {
        if (!viewer.IsPlayer)
            return;

        int connectionId = viewer.Connection.connectionId;

        for (int i = 0; i < Active.Count; i++)
        {
            IrisElement element = Active[i];
            if (element.IsDestroyed)
                continue;

            element.Canvas.Observers.Remove(connectionId);
            element._shown.Remove(connectionId);
        }
    }

    // Everything a player sees can change on join, role change or spectated target change.
    internal static void RefreshViewer(Player viewer)
    {
        for (int i = 0; i < Active.Count; i++)
        {
            IrisElement element = Active[i];
            if (!element.IsDestroyed)
                element.Refresh(viewer);
        }
    }
    
    // Routing is checked before Audience, which is user code.
    private bool ShouldShow(Player viewer)
    {
        if (!IsVisible)
            return false;

        if (Owner == null)
            return true;

        IrisAudience role = RoleOf(viewer);
        if (role is IrisAudience.None)
            return false;

        try
        {
            return (Audience & role) != IrisAudience.None;
        }
        catch (Exception exception)
        {
            LogError(nameof(Audience), exception);
            return false;
        }
    }

    // How the viewer relates to the owner. Only the owner is routed while not spectating.
    private IrisAudience RoleOf(Player viewer)
    {
        Player? target = IrisPlugin.TargetOf(viewer);

        if (viewer == Owner)
            return target is null ? IrisAudience.Owner : IrisAudience.None;

        if (target != Owner)
            return IrisAudience.None;

        return viewer.Role is RoleTypeId.Overwatch ? IrisAudience.Overwatch : IrisAudience.Spectators;
    }

    // DisplayKit has no per-player despawn: a viewer is spawned on first show, then only toggled.
    // Only authenticated real players view canvases: the host, NPCs and players still joining are skipped, since
    // network messages sent before authentication can softlock the join.
    private void Refresh(Player viewer)
    {
        if (!viewer.IsPlayer || !viewer.IsReady)
            return;

        int connectionId = viewer.Connection.connectionId;
        bool show = ShouldShow(viewer);

        // A missing observer is a viewer to spawn: DisplayKit drops it on disconnect and ForgetViewer on join.
        if (!Canvas.Observers.TryGetValue(connectionId, out ObserverStatus status))
        {
            _shown.Remove(connectionId);
            if (!show)
                return;

            _shown.Add(connectionId);
            Canvas.Spawn(connectionId);
            return;
        }

        bool changed = show ? _shown.Add(connectionId) : _shown.Remove(connectionId);
        if (changed && status == ObserverStatus.Constructed)
            Canvas.SetVisibility(connectionId, show);
    }

    private void OnConstructed(NetworkConnectionToClient connection)
    {
        if (IsDestroyed)
            return;

        if (Player.TryGet(connection.identity, out Player? viewer))
        {
            try
            {
                OnViewerReady(viewer);
            }
            catch (Exception exception)
            {
                LogError(nameof(OnViewerReady), exception);
            }
        }

        // The viewer may have been hidden meanwhile, including by OnViewerReady.
        if (_shown.Contains(connection.connectionId))
            Canvas.Show(connection.connectionId);
    }

    private void LogError(string member, Exception exception)
    {
        Logger.Error($"{GetType().Name}.{member} ({Owner?.Nickname ?? "global"}): {exception}");
    }
}
