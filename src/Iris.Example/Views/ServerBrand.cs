namespace Iris.Example.Views;

/// <summary>
/// Server branding block at the top left, always shown: logo, title, subtitle and an underline rule. Global element.
/// The title and subtitle are set from the constructor or <see cref="SetBrand"/>, shown in capitals.
/// </summary>
/// <param name="title">Title shown in capitals.</param>
/// <param name="subtitle">Subtitle shown in capitals.</param>
public sealed partial class ServerBrand(string title = ServerBrand.DefaultTitle, string subtitle = ServerBrand.DefaultSubtitle)
{
    /// <summary>
    /// Title shown by default.
    /// </summary>
    public const string DefaultTitle = "My Server";

    /// <summary>
    /// Subtitle shown by default.
    /// </summary>
    public const string DefaultSubtitle = "Welcome";

    private string _brandTitle = title;
    private string _brandSubtitle = subtitle;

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

        // Before Build, OnBuilt shows them. The generated field is declared null! but stays null until Build.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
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
