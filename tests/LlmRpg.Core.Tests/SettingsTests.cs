using LlmRpg.Core.Settings;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="GameSettings"/> + <see cref="SettingsRepository"/>:
/// defaults, offered resolutions, language normalization, atomic save/load
/// round-trip and failure-tolerant loading of malformed/unknown files.
/// </summary>
public static class SettingsTests
{
    public static void Run()
    {
        DefaultsAndOfferedResolutions();
        SaveLoadRoundTrip();
        InvalidValuesNormalizeToDefaults();
        MalformedFileFallsBackToDefaults();
    }

    private static void DefaultsAndOfferedResolutions()
    {
        GameSettings defaults = GameSettings.Default.Normalize();
        Checks.Equal(1920, defaults.ResolutionWidth, "default width is 1920");
        Checks.Equal(1080, defaults.ResolutionHeight, "default height is 1080");
        Checks.Equal(CampaignLanguages.English, defaults.Language, "default language is English");
        Checks.Equal(2, defaults.ResolutionIndex, "default resolution index is 1920×1080");
        Checks.Equal("1920 × 1080", defaults.Resolution.Label, "resolution label formats width × height");

        string[] offered = GameSettings.Resolutions.Select(r => r.Label).ToArray();
        Checks.True(offered.Contains("1280 × 720"), "1280×720 offered");
        Checks.True(offered.Contains("1920 × 1080"), "1920×1080 offered");
        Checks.True(offered.Contains("2560 × 1440"), "2560×1440 offered");
        Checks.True(offered.Contains("3840 × 2160"), "3840×2160 offered");
        Checks.Equal(6, CampaignLanguages.All.Count, "six selectable languages");
    }

    private static void SaveLoadRoundTrip()
    {
        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);
            var settings = new GameSettings
            {
                ResolutionWidth = 2560,
                ResolutionHeight = 1440,
                Language = CampaignLanguages.Japanese,
            };

            repo.Save(settings);
            Checks.True(File.Exists(repo.FilePath), "settings.json written");
            Checks.True(repo.FilePath.EndsWith("settings.json", StringComparison.Ordinal), "file named settings.json");
            Checks.True(!File.Exists(repo.FilePath + ".tmp"), "no temp file left behind");

            GameSettings loaded = repo.Load();
            Checks.Equal(2560, loaded.ResolutionWidth, "saved width round-trips");
            Checks.Equal(1440, loaded.ResolutionHeight, "saved height round-trips");
            Checks.Equal(CampaignLanguages.Japanese, loaded.Language, "saved language round-trips");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void InvalidValuesNormalizeToDefaults()
    {
        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);
            Directory.CreateDirectory(root);
            File.WriteAllText(repo.FilePath,
                "{\"resolution_width\": 999, \"resolution_height\": 111, \"language\": \"klingon\"}");

            GameSettings loaded = repo.Load();
            Checks.Equal(1920, loaded.ResolutionWidth, "unknown resolution width falls back to default");
            Checks.Equal(1080, loaded.ResolutionHeight, "unknown resolution height falls back to default");
            Checks.Equal(CampaignLanguages.English, loaded.Language, "unknown language falls back to English");

            // Saving an unnormalized draft writes the normalized values.
            repo.Save(new GameSettings { ResolutionWidth = 123, ResolutionHeight = 456, Language = "Japanese" });
            GameSettings normalized = repo.Load();
            Checks.Equal(1920, normalized.ResolutionWidth, "save normalizes unknown width");
            Checks.Equal(1080, normalized.ResolutionHeight, "save normalizes unknown height");
            Checks.Equal(CampaignLanguages.Japanese, normalized.Language, "save normalizes language id");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void MalformedFileFallsBackToDefaults()
    {
        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);
            Directory.CreateDirectory(root);
            File.WriteAllText(repo.FilePath, "{ not valid json");
            GameSettings loaded = repo.Load();
            Checks.Equal(1920, loaded.ResolutionWidth, "malformed file -> default width");
            Checks.Equal(1080, loaded.ResolutionHeight, "malformed file -> default height");
            Checks.Equal(CampaignLanguages.English, loaded.Language, "malformed file -> English");

            var missingRepo = new SettingsRepository(Path.Combine(root, "missing"));
            GameSettings missing = missingRepo.Load();
            Checks.Equal(1920, missing.ResolutionWidth, "missing file -> default width");
            Checks.Equal(CampaignLanguages.English, missing.Language, "missing file -> English");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "llm-rpg-settings-" + Guid.NewGuid().ToString("N"));

    private static void Cleanup(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch (Exception)
        {
            // best-effort test cleanup
        }
    }
}
