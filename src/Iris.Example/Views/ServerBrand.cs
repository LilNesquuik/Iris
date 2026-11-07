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

        _title.Content = title.ToUpperInvariant();
        _subtitle.Content = subtitle.ToUpperInvariant();
    }

    partial void OnBuilt()
    {
        SetBrand(_brandTitle, _brandSubtitle);
    }
}
