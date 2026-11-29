using System;

namespace Iris;

/// <summary>
/// Who sees an element of a player's collection. Ignored by elements of <see cref="IrisCollection.Global"/>, which
/// everyone sees.
/// </summary>
[Flags]
public enum IrisAudience
{
    /// <summary>
    /// Nobody: the element is hidden from everyone. Why ???
    /// </summary>
    None = 0,

    /// <summary>
    /// The owner, while they spectate nobody.
    /// </summary>
    Owner = 1,

    /// <summary>
    /// The players spectating the owner, except those in the Overwatch role.
    /// </summary>
    Spectators = 2,

    /// <summary>
    /// The players in the Overwatch role spectating the owner.
    /// </summary>
    Overwatch = 4,

    /// <summary>
    /// The owner and everyone spectating them.
    /// </summary>
    All = Owner | Spectators | Overwatch,
}
