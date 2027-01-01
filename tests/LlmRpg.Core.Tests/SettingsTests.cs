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
        ModelFileRoundTripAndNormalization();
        GpuDeviceRoundTripAndNormalization();
        InferenceTypeRoundTripAndFallback();
        ModelCatalogListsAndResolves();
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

    private static void ModelFileRoundTripAndNormalization()
    {
        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);
            repo.Save(new GameSettings
            {
                ModelFile = "raon-1-nano-Q4_K_M.gguf",
            });
            Checks.Equal("raon-1-nano-Q4_K_M.gguf", repo.Load().ModelFile, "saved model file round-trips");

            repo.Save(new GameSettings { ModelFile = "../evil.gguf" });
            Checks.True(repo.Load().ModelFile is null, "path traversal model file normalized to null");

            repo.Save(new GameSettings { ModelFile = "not-a-model.bin" });
            Checks.True(repo.Load().ModelFile is null, "non-gguf model file normalized to null");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void GpuDeviceRoundTripAndNormalization()
    {
        Checks.Equal(99, GameSettings.Default.GpuLayers, "default GPU layers is all layers");
        Checks.True(GameSettings.Default.VulkanDevice is null, "default Vulkan device is auto");

        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);
            repo.Save(new GameSettings { GpuLayers = 99, VulkanDevice = "Vulkan1" });
            GameSettings loaded = repo.Load();
            Checks.Equal(99, loaded.GpuLayers, "saved GPU layers round-trip");
            Checks.Equal("Vulkan1", loaded.VulkanDevice, "saved Vulkan device round-trips");

            // Case-insensitive prefix + leading zeros canonicalize.
            repo.Save(new GameSettings { GpuLayers = 99, VulkanDevice = " vulkan03 " });
            Checks.Equal("Vulkan3", repo.Load().VulkanDevice, "device id canonicalizes");

            // CPU-only inference drops the device pin.
            repo.Save(new GameSettings { GpuLayers = 0, VulkanDevice = "Vulkan1" });
            loaded = repo.Load();
            Checks.Equal(0, loaded.GpuLayers, "CPU-only layers round-trip");
            Checks.True(loaded.VulkanDevice is null, "CPU-only clears the device pin");

            // Unknown layer counts and malformed device ids fall back.
            repo.Save(new GameSettings { GpuLayers = 42, VulkanDevice = "Vulkan1" });
            Checks.Equal(99, repo.Load().GpuLayers, "unknown GPU layers fall back to all layers");
            repo.Save(new GameSettings { GpuLayers = 99, VulkanDevice = "RTX 4090" });
            Checks.True(repo.Load().VulkanDevice is null, "friendly name is not a device id");
            repo.Save(new GameSettings { GpuLayers = 99, VulkanDevice = "Vulkan" });
            Checks.True(repo.Load().VulkanDevice is null, "device without an index is invalid");
            repo.Save(new GameSettings { GpuLayers = 99, VulkanDevice = "Vulkan-1" });
            Checks.True(repo.Load().VulkanDevice is null, "negative device index is invalid");

            Checks.Equal("Vulkan0", VulkanDeviceDiscovery.DeviceIdForIndex(0), "device id for index 0");
            Checks.Equal("Vulkan2", VulkanDeviceDiscovery.DeviceIdForIndex(2), "device id for index 2");
            // Enumeration must never throw (empty when no Vulkan loader).
            IReadOnlyList<VulkanDeviceInfo> devices = VulkanDeviceDiscovery.Enumerate();
            Checks.True(devices.Count >= 0, "Vulkan enumeration returns a list");
            foreach (VulkanDeviceInfo device in devices)
            {
                Checks.True(
                    GameSettings.NormalizeVulkanDevice(device.Id) == device.Id,
                    $"enumerated id {device.Id} is canonical");
                Checks.True(!string.IsNullOrWhiteSpace(device.Name), "enumerated device has a name");
            }
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void InferenceTypeRoundTripAndFallback()
    {
        // Default (absent key) is Vulkan.
        Checks.Equal(InferenceType.Vulkan, GameSettings.Default.InferenceType, "default inference type is Vulkan");
        Checks.Equal(InferenceType.Vulkan, GameSettings.Default.Normalize().InferenceType, "normalized default inference type is Vulkan");
        Checks.Equal(
            "vulkan", InferenceTypes.ToPersistedValue(InferenceType.Vulkan), "Vulkan persists as \"vulkan\"");
        Checks.Equal(
            "cuda12", InferenceTypes.ToPersistedValue(InferenceType.Cuda12), "CUDA 12 persists as \"cuda12\"");
        Checks.Equal(
            "cuda13", InferenceTypes.ToPersistedValue(InferenceType.Cuda13), "CUDA 13 persists as \"cuda13\"");
        Checks.Equal(
            "cpu", InferenceTypes.ToPersistedValue(InferenceType.Cpu), "CPU persists as \"cpu\"");

        // Picker order: Vulkan, CUDA 12, CUDA 13, CPU.
        Checks.Equal(4, InferenceTypes.All.Count, "exactly four inference types");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.All[0], "first inference type is Vulkan");
        Checks.Equal(InferenceType.Cuda12, InferenceTypes.All[1], "second inference type is CUDA 12");
        Checks.Equal(InferenceType.Cuda13, InferenceTypes.All[2], "third inference type is CUDA 13");
        Checks.Equal(InferenceType.Cpu, InferenceTypes.All[3], "fourth inference type is CPU");
        Checks.True(InferenceTypes.IsGpuBackend(InferenceType.Vulkan), "Vulkan is a GPU backend");
        Checks.True(InferenceTypes.IsGpuBackend(InferenceType.Cuda12), "CUDA 12 is a GPU backend");
        Checks.True(InferenceTypes.IsGpuBackend(InferenceType.Cuda13), "CUDA 13 is a GPU backend");
        Checks.True(!InferenceTypes.IsGpuBackend(InferenceType.Cpu), "CPU is not a GPU backend");

        // Parsing is case-insensitive and separator-tolerant; unknown -> Vulkan.
        Checks.Equal(InferenceType.Cuda13, InferenceTypes.Parse("CUDA13"), "uppercase CUDA13 parses");
        Checks.Equal(InferenceType.Cuda12, InferenceTypes.Parse(" cuda-12 "), "cuda-12 with spaces parses");
        Checks.Equal(InferenceType.Cuda13, InferenceTypes.Parse("cuda_13"), "cuda_13 parses");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.Parse("rocm"), "unknown inference type falls back to Vulkan");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.Parse("sycl"), "SYCL falls back to Vulkan");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.Parse(null), "null inference type falls back to Vulkan");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.Parse(""), "blank inference type falls back to Vulkan");
        Checks.Equal(InferenceType.Vulkan, InferenceTypes.Normalize((InferenceType)99), "undefined enum value normalizes to Vulkan");

        string root = TempRoot();
        try
        {
            var repo = new SettingsRepository(root);

            // All four values round-trip as strings, not numbers.
            (InferenceType Type, string Persisted)[] cases =
            [
                (InferenceType.Vulkan, "vulkan"),
                (InferenceType.Cuda12, "cuda12"),
                (InferenceType.Cuda13, "cuda13"),
                (InferenceType.Cpu, "cpu"),
            ];
            foreach ((InferenceType type, string persisted) in cases)
            {
                repo.Save(new GameSettings { InferenceType = type });
                Checks.Equal(type, repo.Load().InferenceType, $"inference type {persisted} round-trips");
                Checks.True(
                    File.ReadAllText(repo.FilePath).Contains($"\"inference_type\": \"{persisted}\"", StringComparison.Ordinal),
                    $"settings.json stores \"inference_type\": \"{persisted}\"");
            }

            // Invalid stored values fall back to Vulkan without crashing.
            Directory.CreateDirectory(root);
            File.WriteAllText(repo.FilePath, "{\"inference_type\": \"rocm\"}");
            Checks.Equal(InferenceType.Vulkan, repo.Load().InferenceType, "stored \"rocm\" falls back to Vulkan");
            File.WriteAllText(repo.FilePath, "{\"inference_type\": \"\"}");
            Checks.Equal(InferenceType.Vulkan, repo.Load().InferenceType, "stored empty inference_type falls back to Vulkan");
            File.WriteAllText(repo.FilePath, "{\"inference_type\": 42}");
            Checks.Equal(InferenceType.Vulkan, repo.Load().InferenceType, "stored numeric inference_type falls back to Vulkan");
            File.WriteAllText(repo.FilePath, "{\"language\": \"english\"}");
            Checks.Equal(InferenceType.Vulkan, repo.Load().InferenceType, "absent inference_type defaults to Vulkan");

            // Relevance normalization: CPU forces CPU-only layers and drops
            // the device pin; CUDA drops the Vulkan pin but keeps layers.
            repo.Save(new GameSettings { InferenceType = InferenceType.Cpu, GpuLayers = 99, VulkanDevice = "Vulkan1" });
            GameSettings cpuLoaded = repo.Load();
            Checks.Equal(InferenceType.Cpu, cpuLoaded.InferenceType, "CPU inference type round-trips with GPU draft");
            Checks.Equal(0, cpuLoaded.GpuLayers, "CPU inference type forces CPU-only layers");
            Checks.True(cpuLoaded.VulkanDevice is null, "CPU inference type clears the Vulkan pin");

            repo.Save(new GameSettings { InferenceType = InferenceType.Cuda12, GpuLayers = 99, VulkanDevice = "Vulkan1" });
            GameSettings cudaLoaded = repo.Load();
            Checks.Equal(99, cudaLoaded.GpuLayers, "CUDA keeps all-layers");
            Checks.True(cudaLoaded.VulkanDevice is null, "CUDA clears the Vulkan-only pin");

            repo.Save(new GameSettings { InferenceType = InferenceType.Vulkan, GpuLayers = 99, VulkanDevice = "Vulkan1" });
            Checks.Equal("Vulkan1", repo.Load().VulkanDevice, "Vulkan keeps the device pin");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void ModelCatalogListsAndResolves()
    {
        string root = TempRoot();
        try
        {
            string modelsDir = ModelCatalog.ModelsDirectory(root);
            Checks.Equal(Path.Combine(root, "models"), modelsDir, "models directory resolves under save root");
            Directory.CreateDirectory(modelsDir);
            File.WriteAllText(Path.Combine(modelsDir, "zeta.gguf"), "");
            File.WriteAllText(Path.Combine(modelsDir, "alpha.GGUF"), "");
            File.WriteAllText(Path.Combine(modelsDir, "notes.txt"), "");
            Directory.CreateDirectory(Path.Combine(modelsDir, "nested"));
            File.WriteAllText(Path.Combine(modelsDir, "nested", "nested.gguf"), "");

            IReadOnlyList<string> files = ModelCatalog.ListGgufFiles(modelsDir);
            Checks.Equal(2, files.Count, "lists only top-level gguf files");
            Checks.Equal("alpha.GGUF", files[0], "models sorted case-insensitively (alpha)");
            Checks.Equal("zeta.gguf", files[1], "models sorted case-insensitively (zeta)");
            Checks.Equal(0, ModelCatalog.ListGgufFiles(Path.Combine(root, "missing")).Count, "missing models dir -> empty list");

            Checks.Equal("zeta.gguf", ModelCatalog.DefaultSelection(files, "zeta.gguf"), "configured selection kept when present");
            Checks.Equal("alpha.GGUF", ModelCatalog.DefaultSelection(files, "gone.gguf"), "missing configured selection -> first file");
            Checks.Equal(
                Path.Combine(modelsDir, "zeta.gguf"),
                ModelCatalog.ResolvePath(modelsDir, "zeta.gguf"),
                "selected model resolves its path");

            File.WriteAllText(Path.Combine(modelsDir, ModelCatalog.DefaultGemmaFile), "");
            IReadOnlyList<string> withGemma = ModelCatalog.ListGgufFiles(modelsDir);
            Checks.Equal(ModelCatalog.DefaultGemmaFile, ModelCatalog.DefaultSelection(withGemma), "default selection prefers gemma");
            Checks.Equal(
                Path.Combine(modelsDir, ModelCatalog.DefaultGemmaFile),
                ModelCatalog.ResolvePath(modelsDir, "gone.gguf"),
                "missing configured model falls back to gemma");
            Checks.Equal(
                Path.Combine(modelsDir, ModelCatalog.DefaultGemmaFile),
                ModelCatalog.ResolvePath(modelsDir, "../evil.gguf"),
                "path traversal model name is ignored");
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
