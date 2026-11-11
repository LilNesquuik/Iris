using LabApi.Features.Wrappers;

namespace Iris.Example.Views;

/// <summary>
/// Server branding block at the top left, always shown: logo, title, subtitle and an underline rule. Global element.
/// The title and subtitle are set from the constructor or <see cref="SetBrand"/>.
/// </summary>
public sealed partial class ServerBrand
{
    /// <summary>
    /// Title shown by default.
    /// </summary>
    public const string DefaultTitle = "My Server";

    /// <summary>
    /// Subtitle shown by default.
    /// </summary>
    public const string DefaultSubtitle = "Welcome";

    private string _brandTitle;
    private string _brandSubtitle;

    /// <summary>
    /// Creates the block with its title and subtitle, shown in capitals.
    /// </summary>
    public ServerBrand(string title = DefaultTitle, string subtitle = DefaultSubtitle)
    {
        _brandTitle = title;
        _brandSubtitle = subtitle;
    }

    /// <summary>
    /// Below <see cref="DayCycle"/>.
    /// </summary>
    public override int? SortOrder => 10;

    /// <summary>
    /// Changes the title and subtitle, shown in capitals.
    /// </summary>
    public void SetBrand(string title, string subtitle)
    {
        _brandTitle = title;
        _brandSubtitle = subtitle;

        // Before Build, OnBuilt shows them.
        if (_title == null)
            return;

        // DisplayKit breaks the update message of an empty string: null shows an empty text.
        _title.Content = title.Length == 0 ? null : title.ToUpperInvariant();
        _subtitle.Content = subtitle.Length == 0 ? null : subtitle.ToUpperInvariant();
    }

    /// <inheritdoc/>
    protected override void OnViewerReady(Player viewer)
    {
        // Sent again for the viewer whose client was building the canvas when SetBrand ran.
        SetBrand(_brandTitle, _brandSubtitle);
    }

    partial void OnBuilt()
    {
        SetBrand(_brandTitle, _brandSubtitle);
    }
}
