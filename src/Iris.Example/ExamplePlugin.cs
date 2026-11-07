using System;
using Iris.Example.Views;
using LabApi.Features;
using LabApi.Loader.Features.Plugins;

namespace Iris.Example;

/// <summary>
/// Sample plugin with two global views designed in Iris.Editor: the server branding at the top left and the day
/// cycle at the top center.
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
        IrisCollection.Global.Add(new ServerBrand());
        IrisCollection.Global.Add(new DayCycle());
    }

    /// <inheritdoc/>
    public override void Disable()
    {
        IrisCollection.RemoveFromAll<ServerBrand>();
        IrisCollection.RemoveFromAll<DayCycle>();
    }
}
