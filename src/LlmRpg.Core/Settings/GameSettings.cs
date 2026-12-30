using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Settings;

/// <summary>
/// One selectable window resolution (16:9, matching the 1024×576 virtual UI
/// canvas). <see cref="Label"/> is the player-facing display text.
/// </summary>
/// <param name="Width">Backbuffer width in pixels.</param>
/// <param name="Height">Backbuffer height in pixels.</param>
public sealed record ResolutionOption(int Width, int Height)
{
    /// <summary>The display label shown in the settings screen (e.g. "1920 × 1080").</summary>
    public string Label => $"{Width} × {Height}";
}

/// <summary>
/// The persisted global game settings (settings.json in the save root):
/// window resolution + default language. The settings screen edits a draft
/// copy and <see cref="SettingsRepository.Save"/> writes it on Save; startup
/// loads it before the window opens so the saved resolution is applied to
/// the initial backbuffer.
/// </summary>
public sealed record GameSettings
{
    /// <summary>The stable file name under the save root.</summary>
    public const string FileName = "settings.json";

    /// <summary>Default resolution width — standard HD (the pre-settings default).</summary>
    public const int DefaultWidth = 1920;

    /// <summary>Default resolution height — standard HD (the pre-settings default).</summary>
    public const int DefaultHeight = 1080;

    /// <summary>The ordered resolution choices offered in the settings screen.</summary>
    public static IReadOnlyList<ResolutionOption> Resolutions { get; } =
    [
        new(1280, 720),
        new(1600, 900),
        new(1920, 1080),
        new(2560, 1440),
        new(3840, 2160),
    ];

    /// <summary>The default settings (1920×1080, English).</summary>
    public static GameSettings Default => new();

    /// <summary>The selected backbuffer width in pixels.</summary>
    [JsonPropertyName("resolution_width")]
    public int ResolutionWidth { get; init; } = DefaultWidth;

    /// <summary>The selected backbuffer height in pixels.</summary>
    [JsonPropertyName("resolution_height")]
    public int ResolutionHeight { get; init; } = DefaultHeight;

    /// <summary>
    /// The selected language id (see <see cref="CampaignLanguages"/>); used
    /// as the default language for newly created campaigns.
    /// </summary>
    [JsonPropertyName("language")]
    public string Language { get; init; } = CampaignLanguages.English;

    /// <summary>
    /// The resolution option matching this settings record, or the default
    /// option when the stored width/height are not in the offered list.
    /// </summary>
    public ResolutionOption Resolution => FindResolution(ResolutionWidth, ResolutionHeight) ?? Resolutions[2];

    /// <summary>Index of the selected resolution in <see cref="Resolutions"/> (default index when unknown).</summary>
    public int ResolutionIndex
    {
        get
        {
            for (int i = 0; i < Resolutions.Count; i++)
            {
                if (Resolutions[i].Width == ResolutionWidth && Resolutions[i].Height == ResolutionHeight)
                {
                    return i;
                }
            }

            return 2; // 1920×1080 (the default; the list always contains it)
        }
    }

    /// <summary>
    /// Returns a copy with an offered resolution and a known language id;
    /// invalid persisted values fall back to the defaults so old or hand-
    /// edited settings files stay readable.
    /// </summary>
    public GameSettings Normalize()
    {
        ResolutionOption resolution = FindResolution(ResolutionWidth, ResolutionHeight) ?? new(DefaultWidth, DefaultHeight);
        return this with
        {
            ResolutionWidth = resolution.Width,
            ResolutionHeight = resolution.Height,
            Language = CampaignLanguages.Normalize(Language),
        };
    }

    /// <summary>Finds an offered resolution by exact dimensions, or null.</summary>
    public static ResolutionOption? FindResolution(int width, int height)
    {
        foreach (ResolutionOption option in Resolutions)
        {
            if (option.Width == width && option.Height == height)
            {
                return option;
            }
        }

        return null;
    }
}

/// <summary>
/// Reads and writes <c>&lt;root&gt;/settings.json</c> atomically (tmp +
/// rename, the SaveRepository convention). <see cref="Load"/> is failure-
/// tolerant: a missing, unreadable, malformed or out-of-range file falls
/// back to <see cref="GameSettings.Default"/> so startup never breaks on a
/// bad settings file. <see cref="Save"/> validates/normalizes and throws on
/// IO failure (the settings screen shows the error as a toast).
/// </summary>
public sealed class SettingsRepository
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <param name="root">The save root directory (required).</param>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="root"/> is blank.</exception>
    public SettingsRepository(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("The settings root must not be blank.", nameof(root));
        }

        Root = root;
        FilePath = Path.Combine(root, GameSettings.FileName);
    }

    /// <summary>The save root directory.</summary>
    public string Root { get; }

    /// <summary>The full path of the settings file.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Loads the persisted settings, or the defaults when the file is
    /// missing, malformed or unreadable. Never throws for a bad file.
    /// </summary>
    public GameSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return GameSettings.Default.Normalize();
            }

            string json = File.ReadAllText(FilePath);
            GameSettings? loaded = JsonSerializer.Deserialize<GameSettings>(json);
            return (loaded ?? GameSettings.Default).Normalize();
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException
            or ArgumentException)
        {
            return GameSettings.Default.Normalize();
        }
    }

    /// <summary>
    /// Atomically writes the normalized settings to
    /// <see cref="FilePath"/> (tmp + rename, matching SaveRepository).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is null.</exception>
    public void Save(GameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        GameSettings normalized = settings.Normalize();
        Directory.CreateDirectory(Root);
        string tempPath = FilePath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(normalized, Options));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception)
            {
                // best-effort temp cleanup
            }

            throw;
        }
    }
}
