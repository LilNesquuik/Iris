using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using LabApi.Features.Console;
using LabApi.Features.Wrappers;

namespace Iris;

/// <summary>
/// The elements of one player, or of everyone for <see cref="Global"/>. A player's collection is created on first
/// use and destroyed with its elements when they leave.
/// <para>
/// Default elements, added with <see cref="AddDefault{T}(Func{T})"/>, are created in every player's collection when
/// they join.
/// </para>
/// </summary>
public sealed class IrisCollection
{
    private static readonly Dictionary<Player, IrisCollection> Collections = [];
    private static readonly List<KeyValuePair<Type, Func<IrisElement>>> Defaults = [];

    private readonly List<IrisElement> _elements = [];

    private IrisCollection(Player? owner)
    {
        Owner = owner;
    }

    /// <summary>
    /// Elements shown to every player, late joiners included. Filter with <see cref="IrisElement.IsVisibleTo"/> for a
    /// team or group element.
    /// </summary>
    public static IrisCollection Global { get; } = new(null);

    /// <summary>
    /// The player who owns this collection. Null for <see cref="Global"/>.
    /// </summary>
    public Player? Owner { get; }

    /// <summary>
    /// The live elements of this collection, in insertion order. Iterate by index to avoid allocations.
    /// </summary>
    public IReadOnlyList<IrisElement> Elements => _elements;

    // --- Collections ---

    /// <summary>
    /// The collection of <paramref name="player"/>, created on first use.
    /// </summary>
    public static IrisCollection Get(Player player)
    {
        if (Collections.TryGetValue(player, out IrisCollection collection))
            return collection;

        collection = new IrisCollection(player);
        Collections.Add(player, collection);
        return collection;
    }

    /// <summary>
    /// The collection of <paramref name="player"/>, without creating it.
    /// </summary>
    public static bool TryGet(Player player, [NotNullWhen(true)] out IrisCollection? collection)
    {
        return Collections.TryGetValue(player, out collection);
    }

    // --- Defaults ---

    /// <summary>
    /// Creates a <typeparamref name="T"/> with <paramref name="factory"/> in the collection of every connected player,
    /// then of every player who joins. Players who already have a <typeparamref name="T"/> are skipped. The factory
    /// must return a new element on every call. False if <typeparamref name="T"/> is already a default.
    /// </summary>
    public static bool AddDefault<T>(Func<T> factory) where T : IrisElement
    {
        Type type = typeof(T);
        if (IndexOfDefault(type) >= 0)
            return false;

        Defaults.Add(new KeyValuePair<Type, Func<IrisElement>>(type, factory));

        // Same filter as Player.ReadyList, without its LINQ allocation.
        foreach (Player player in Player.Dictionary.Values)
        {
            if (player.IsDummy || player is { IsPlayer: true, IsReady: true })
                CreateDefault(player, type, factory);
        }

        return true;
    }

    /// <summary>
    /// <see cref="AddDefault{T}(Func{T})"/> with the parameterless constructor of <typeparamref name="T"/>.
    /// </summary>
    public static bool AddDefault<T>() where T : IrisElement, new()
    {
        return AddDefault(static () => new T());
    }

    /// <summary>
    /// Stops creating <typeparamref name="T"/> for joining players and destroys every <typeparamref name="T"/> in all
    /// collections, like <see cref="RemoveFromAll{T}"/>. False if <typeparamref name="T"/> was not a default.
    /// </summary>
    public static bool RemoveDefault<T>() where T : IrisElement
    {
        int index = IndexOfDefault(typeof(T));
        if (index < 0)
            return false;

        Defaults.RemoveAt(index);
        RemoveFromAll<T>();
        return true;
    }

    /// <summary>
    /// Destroys every <typeparamref name="T"/>, subtypes included, in every player collection and in
    /// <see cref="Global"/>. Call it when the plugin owning <typeparamref name="T"/> is disabled. Returns the number
    /// destroyed.
    /// </summary>
    public static int RemoveFromAll<T>() where T : IrisElement
    {
        int count = Global.Remove<T>();

        foreach (IrisCollection collection in Collections.Values)
            count += collection.Remove<T>();

        return count;
    }

    // --- Elements ---

    /// <summary>
    /// Adds <paramref name="element"/>: it is built, shown to those who can see it, and starts receiving updates.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="element"/> was already added to a collection.</exception>
    public T Add<T>(T element) where T : IrisElement
    {
        element.Initialize(Owner);
        _elements.Add(element);
        return element;
    }

    /// <summary>
    /// The first <typeparamref name="T"/>, subtypes included, or a new one from its parameterless constructor.
    /// </summary>
    public T GetOrAdd<T>() where T : IrisElement, new()
    {
        return TryGet(out T? existing) ? existing : Add(new T());
    }

    /// <summary>
    /// The first <typeparamref name="T"/>, subtypes included, or a new one from <paramref name="factory"/>.
    /// </summary>
    public T GetOrAdd<T>(Func<T> factory) where T : IrisElement
    {
        return TryGet(out T? existing) ? existing : Add(factory());
    }

    /// <summary>
    /// The first <typeparamref name="T"/>, subtypes included.
    /// </summary>
    public bool TryGet<T>([NotNullWhen(true)] out T? element) where T : IrisElement
    {
        for (int i = 0; i < _elements.Count; i++)
        {
            if (_elements[i] is T match)
            {
                element = match;
                return true;
            }
        }

        element = null;
        return false;
    }

    /// <summary>
    /// Adds every <typeparamref name="T"/>, subtypes included, to <paramref name="results"/>. Returns the number added.
    /// </summary>
    public int GetAll<T>(List<T> results) where T : IrisElement
    {
        int count = 0;

        for (int i = 0; i < _elements.Count; i++)
        {
            if (_elements[i] is T match)
            {
                results.Add(match);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Destroys <paramref name="element"/>. False if it is not in this collection.
    /// </summary>
    public bool Remove(IrisElement element)
    {
        if (!_elements.Remove(element))
            return false;

        element.Destroy();
        return true;
    }

    /// <summary>
    /// Destroys every <typeparamref name="T"/>, subtypes included. Returns the number destroyed.
    /// </summary>
    public int Remove<T>() where T : IrisElement
    {
        int count = 0;

        for (int i = _elements.Count - 1; i >= 0; i--)
        {
            IrisElement element = _elements[i];
            if (element is not T)
                continue;

            _elements.RemoveAt(i);
            element.Destroy();
            count++;
        }

        return count;
    }

    // --- Lifecycle ---

    internal static void CreateDefaults(Player player)
    {
        for (int i = 0; i < Defaults.Count; i++)
            CreateDefault(player, Defaults[i].Key, Defaults[i].Value);
    }

    internal static void Destroy(Player player)
    {
        if (Collections.Remove(player, out IrisCollection collection))
            collection.DestroyElements();
    }

    internal static void DestroyAll()
    {
        foreach (IrisCollection collection in Collections.Values)
            collection.DestroyElements();

        Collections.Clear();
        Global.DestroyElements();
        IrisElement.ClearActive();
    }

    private static int IndexOfDefault(Type type)
    {
        for (int i = 0; i < Defaults.Count; i++)
        {
            if (Defaults[i].Key == type)
                return i;
        }

        return -1;
    }

    // Factories belong to other plugins: one failing must not block the others or the join.
    private static void CreateDefault(Player player, Type type, Func<IrisElement> factory)
    {
        try
        {
            IrisCollection collection = Get(player);
            if (!collection.Contains(type))
                collection.Add(factory());
        }
        catch (Exception exception)
        {
            Logger.Error($"Default {type.Name} for {player.Nickname}: {exception}");
        }
    }

    private bool Contains(Type type)
    {
        for (int i = 0; i < _elements.Count; i++)
        {
            if (type.IsInstanceOfType(_elements[i]))
                return true;
        }

        return false;
    }

    private void DestroyElements()
    {
        for (int i = 0; i < _elements.Count; i++)
            _elements[i].Destroy();

        _elements.Clear();
    }
}
