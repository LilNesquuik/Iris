using System.Globalization;
using System.Text.Json;

namespace Iris.Editor;

/// <summary>
/// Languages of the editor's interface. The generated code is always in English.
/// </summary>
internal enum Language
{
    English = 0,
    French = 1,
    Spanish = 2,
}

/// <summary>
/// The editor's language and tutorial state, saved between sessions. Texts live in Resources/Strings.resx (English) and its .fr and .es
/// translations, read through the generated <see cref="Strings"/> class.
/// </summary>
internal static class L
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Iris.Editor", "settings.json");

    private const int MaxRecent = 10;

    private static readonly List<string> Recent = [];

    private static Language _current;

    /// <summary>
    /// Reads the saved settings. Call before any text is read: until then <see cref="Strings"/> follows the system
    /// culture.
    /// </summary>
    public static void Load()
    {
        EditorSettings? saved = Read();
        TutorialSeen = saved?.TutorialSeen ?? false;
        Recent.Clear();
        Recent.AddRange((saved?.RecentProjects ?? []).Where(path => !string.IsNullOrWhiteSpace(path)).Take(MaxRecent));
        Current = Enum.TryParse(saved?.Language, out Language language) ? language : SystemLanguage();
    }

    /// <summary>
    /// Language names in their own language, in <see cref="Language"/> order.
    /// </summary>
    public static string[] Names { get; } = ["English", "Français", "Español"];

    /// <summary>
    /// The saved choice, or the system language when it is French or Spanish.
    /// </summary>
    public static Language Current
    {
        get => _current;
        set
        {
            _current = value;
            Strings.Culture = value switch
            {
                Language.French => CultureInfo.GetCultureInfo("fr"),
                Language.Spanish => CultureInfo.GetCultureInfo("es"),
                _ => CultureInfo.InvariantCulture,
            };
        }
    }

    /// <summary>
    /// Whether the tutorial was finished or skipped once.
    /// </summary>
    public static bool TutorialSeen { get; set; }

    /// <summary>
    /// Folders of the projects opened before, most recent first.
    /// </summary>
    public static IReadOnlyList<string> RecentProjects => Recent;

    /// <summary>
    /// Moves <paramref name="directory"/> to the top of <see cref="RecentProjects"/>. Returns false when it was already there.
    /// </summary>
    public static bool AddRecent(string directory)
    {
        if (Recent.Count > 0 && SamePath(Recent[0], directory))
            return false;

        Recent.RemoveAll(path => SamePath(path, directory));
        Recent.Insert(0, directory);

        if (Recent.Count > MaxRecent)
            Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);

        Save();
        return true;
    }

    public static void RemoveRecent(string directory)
    {
        Recent.RemoveAll(path => SamePath(path, directory));
        Save();
    }

    public static void ClearRecent()
    {
        Recent.Clear();
        Save();
    }

    /// <summary>
    /// Fills a resource template, such as <c>Strings.StatusSavedX</c>, with numbers in the editor's language.
    /// </summary>
    public static string F(string template, params object?[] args)
    {
        return string.Format(Strings.Culture, template, args);
    }

    /// <summary>
    /// The resource named <paramref name="key"/>, for keys built at runtime (styles, sections, backdrops).
    /// </summary>
    public static string Get(string key)
    {
        return Find(key) ?? key;
    }

    public static string? Find(string key)
    {
        return Strings.ResourceManager.GetString(key, Strings.Culture);
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new EditorSettings(Current.ToString(), TutorialSeen, Recent)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The choice only lasts for this session.
        }
    }

    private static EditorSettings? Read()
    {
        try
        {
            return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(SettingsPath)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static Language SystemLanguage()
    {
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "fr" => Language.French,
            "es" => Language.Spanish,
            _ => Language.English,
        };
    }
}

/// <summary>
/// Saved in <c>%APPDATA%\Iris.Editor\settings.json</c>.
/// </summary>
internal sealed record EditorSettings(string? Language, bool TutorialSeen = false, List<string>? RecentProjects = null);
