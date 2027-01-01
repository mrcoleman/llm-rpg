using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Settings;

/// <summary>One selectable 16:9 window resolution.</summary>
public sealed record ResolutionOption(int Width, int Height)
{
    public string Label => $"{Width} × {Height}";
}

/// <summary>
/// Persisted global settings (<c>settings.json</c> in the save root):
/// window resolution, default language, the campaign-generation model
/// file under <c>&lt;save-root&gt;/models</c>, the inference type, and
/// the inference GPU (layer count + pinned Vulkan device).
/// </summary>
public sealed record GameSettings
{
    public const string FileName = "settings.json";

    public const int DefaultWidth = 1920;

    public const int DefaultHeight = 1080;

    /// <summary>GPU layer count for CPU-only inference.</summary>
    public const int GpuCpuOnly = 0;

    /// <summary>GPU layer count for all layers on the selected GPU.</summary>
    public const int GpuAllLayers = 99;

    /// <summary>Default GPU layer count (all layers).</summary>
    public const int DefaultGpuLayers = GpuAllLayers;

    /// <summary>The ordered resolution choices offered in the settings screen.</summary>
    public static IReadOnlyList<ResolutionOption> Resolutions { get; } =
    [
        new(1280, 720),
        new(1600, 900),
        new(1920, 1080),
        new(2560, 1440),
        new(3840, 2160),
    ];

    public static GameSettings Default => new();

    [JsonPropertyName("resolution_width")]
    public int ResolutionWidth { get; init; } = DefaultWidth;

    [JsonPropertyName("resolution_height")]
    public int ResolutionHeight { get; init; } = DefaultHeight;

    /// <summary>Language id (<see cref="CampaignLanguages"/>); default for newly created campaigns.</summary>
    [JsonPropertyName("language")]
    public string Language { get; init; } = CampaignLanguages.English;

    /// <summary>
    /// GGUF file name under <c>&lt;save-root&gt;/models</c> for campaign
    /// generation; null/blank means the resolver's default.
    /// </summary>
    [JsonPropertyName("model_file")]
    public string? ModelFile { get; init; }

    /// <summary>
    /// Inference backend family (<c>"vulkan"</c> default, <c>"cuda12"</c>,
    /// <c>"cuda13"</c> or <c>"cpu"</c>). Unknown/invalid stored values
    /// fall back to Vulkan. A change takes effect on the next engine
    /// start / process restart — the native library is chosen once per
    /// process.
    /// </summary>
    [JsonPropertyName("inference_type")]
    [JsonConverter(typeof(InferenceTypeJsonConverter))]
    public InferenceType InferenceType { get; init; } = InferenceTypes.Default;

    /// <summary>
    /// GPU layer count for inference: <see cref="GpuCpuOnly"/> (0) or
    /// <see cref="GpuAllLayers"/> (99); anything else normalizes to
    /// <see cref="DefaultGpuLayers"/>.
    /// </summary>
    [JsonPropertyName("gpu_layers")]
    public int GpuLayers { get; init; } = DefaultGpuLayers;

    /// <summary>
    /// Pinned Vulkan device id (<c>"Vulkan0"</c>, <c>"Vulkan1"</c>, …) to
    /// use for inference; null/blank means auto (the backend picks a
    /// device, preferring the most free VRAM). Ignored when
    /// <see cref="GpuLayers"/> is <see cref="GpuCpuOnly"/>. The
    /// <c>LLMRPG_VULKAN_DEVICE</c> env var overrides this setting.
    /// </summary>
    [JsonPropertyName("vulkan_device")]
    public string? VulkanDevice { get; init; }

    /// <summary>Matching resolution option, or the default when the stored dimensions are not offered.</summary>
    public ResolutionOption Resolution => FindResolution(ResolutionWidth, ResolutionHeight) ?? Resolutions[2];

    /// <summary>Index of the selected resolution (default index when unknown).</summary>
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

            return 2;
        }
    }

    /// <summary>
    /// Returns a copy with an offered resolution and a known language id;
    /// invalid persisted values fall back to the defaults.
    /// </summary>
    public GameSettings Normalize()
    {
        ResolutionOption resolution = FindResolution(ResolutionWidth, ResolutionHeight) ?? new(DefaultWidth, DefaultHeight);
        InferenceType inferenceType = InferenceTypes.Normalize(InferenceType);
        int gpuLayers = GpuLayers is GpuCpuOnly or GpuAllLayers ? GpuLayers : DefaultGpuLayers;
        // CPU inference has no GPU offload; a device pin is meaningless
        // outside Vulkan (CUDA pins use a different device namespace).
        if (inferenceType == InferenceType.Cpu)
        {
            gpuLayers = GpuCpuOnly;
        }

        return this with
        {
            ResolutionWidth = resolution.Width,
            ResolutionHeight = resolution.Height,
            Language = CampaignLanguages.Normalize(Language),
            ModelFile = ModelCatalog.NormalizeFileName(ModelFile),
            InferenceType = inferenceType,
            GpuLayers = gpuLayers,
            VulkanDevice = inferenceType != InferenceType.Vulkan || gpuLayers == GpuCpuOnly
                ? null
                : NormalizeVulkanDevice(VulkanDevice),
        };
    }

    /// <summary>
    /// Canonicalizes a Vulkan device id to <c>"Vulkan&lt;index&gt;"</c>
    /// (case-insensitive prefix, digits only, leading zeros dropped);
    /// returns null for blank or malformed values. Pure string validation —
    /// it does not check that the device exists on this machine, so a
    /// saved pin survives hardware changes until the user re-picks.
    /// </summary>
    public static string? NormalizeVulkanDevice(string? device)
    {
        if (string.IsNullOrWhiteSpace(device))
        {
            return null;
        }

        string trimmed = device.Trim();
        if (!trimmed.StartsWith("Vulkan", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string digits = trimmed["Vulkan".Length..];
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit))
        {
            return null;
        }

        return int.TryParse(digits, out int index) ? $"Vulkan{index}" : null;
    }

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
/// rename). <see cref="Load"/> falls back to <see cref="GameSettings.Default"/>
/// on any missing, unreadable, or malformed file; <see cref="Save"/>
/// normalizes and throws on IO failure.
/// </summary>
public sealed class SettingsRepository
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <param name="root">The save root directory (required, non-blank).</param>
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

    public string Root { get; }

    public string FilePath { get; }

    /// <summary>Loads persisted settings, or the defaults for a missing, malformed, or unreadable file. Never throws for a bad file.</summary>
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

    /// <summary>Atomically writes the normalized settings to <see cref="FilePath"/>.</summary>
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
            }

            throw;
        }
    }
}
