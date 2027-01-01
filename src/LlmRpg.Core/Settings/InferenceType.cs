using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmRpg.Core.Settings;

/// <summary>
/// The persisted inference backend family for campaign generation, as
/// chosen in Settings → Inference. Exactly four values, in picker order
/// (Vulkan is the default). This is a preference only: the native library
/// is chosen once per process, so a change takes effect on the next engine
/// start / process restart, and CUDA 12 vs CUDA 13 is persisted faithfully
/// for the backend loader to resolve (Phase 3). ROCm and SYCL do not
/// exist as LLamaSharp backends and are not options.
/// </summary>
public enum InferenceType
{
    /// <summary>Vendor-agnostic Vulkan backend (default).</summary>
    Vulkan,

    /// <summary>CUDA 12 backend (NVIDIA).</summary>
    Cuda12,

    /// <summary>CUDA 13 backend (NVIDIA).</summary>
    Cuda13,

    /// <summary>CPU-only inference (no GPU offload).</summary>
    Cpu,
}

/// <summary>Stable string mapping and helpers for <see cref="InferenceType"/>.</summary>
public static class InferenceTypes
{
    /// <summary>The default inference type (Vulkan).</summary>
    public const InferenceType Default = InferenceType.Vulkan;

    /// <summary>Picker order: Vulkan, CUDA 12, CUDA 13, CPU.</summary>
    public static IReadOnlyList<InferenceType> All { get; } =
    [
        InferenceType.Vulkan,
        InferenceType.Cuda12,
        InferenceType.Cuda13,
        InferenceType.Cpu,
    ];

    /// <summary>
    /// The stable <c>settings.json</c> value for <paramref name="type"/>:
    /// <c>"vulkan"</c>, <c>"cuda12"</c>, <c>"cuda13"</c> or <c>"cpu"</c>.
    /// An undefined enum value maps to the default (<c>"vulkan"</c>).
    /// </summary>
    public static string ToPersistedValue(InferenceType type) => type switch
    {
        InferenceType.Vulkan => "vulkan",
        InferenceType.Cuda12 => "cuda12",
        InferenceType.Cuda13 => "cuda13",
        InferenceType.Cpu => "cpu",
        _ => "vulkan",
    };

    /// <summary>
    /// Parses a persisted value (case-insensitive; <c>-</c>, <c>_</c> and
    /// spaces are ignored, so <c>"CUDA-12"</c>, <c>"cuda_13"</c> and
    /// <c>"cuda13"</c> all parse). Null, blank or unknown values fall back
    /// to <see cref="Default"/> (Vulkan) — never throws.
    /// </summary>
    public static InferenceType Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Default;
        }

        string normalized = value.Trim().ToLowerInvariant()
            .Replace("-", string.Empty)
            .Replace("_", string.Empty)
            .Replace(" ", string.Empty);
        return normalized switch
        {
            "vulkan" => InferenceType.Vulkan,
            "cuda12" => InferenceType.Cuda12,
            "cuda13" => InferenceType.Cuda13,
            "cpu" => InferenceType.Cpu,
            _ => Default,
        };
    }

    /// <summary>Returns <paramref name="type"/> when defined, else <see cref="Default"/>.</summary>
    public static InferenceType Normalize(InferenceType type) =>
        Enum.IsDefined(type) ? type : Default;

    /// <summary>True for GPU backends (Vulkan / CUDA 12 / CUDA 13); false for CPU.</summary>
    public static bool IsGpuBackend(InferenceType type) =>
        type is InferenceType.Vulkan or InferenceType.Cuda12 or InferenceType.Cuda13;

    /// <summary>Display label for the picker: "Vulkan", "CUDA 12", "CUDA 13", "CPU".</summary>
    public static string DisplayName(InferenceType type) => type switch
    {
        InferenceType.Vulkan => "Vulkan",
        InferenceType.Cuda12 => "CUDA 12",
        InferenceType.Cuda13 => "CUDA 13",
        InferenceType.Cpu => "CPU",
        _ => "Vulkan",
    };

    /// <summary>Index of <paramref name="type"/> in <see cref="All"/> (default index when undefined).</summary>
    public static int IndexOf(InferenceType type)
    {
        for (int i = 0; i < All.Count; i++)
        {
            if (All[i] == type)
            {
                return i;
            }
        }

        return 0;
    }
}

/// <summary>
/// Serializes <see cref="InferenceType"/> as its stable string value
/// (<c>"vulkan"</c> / <c>"cuda12"</c> / <c>"cuda13"</c> / <c>"cpu"</c>)
/// instead of a numeric enum. Unknown, non-string or malformed JSON
/// values deserialize to Vulkan rather than throwing, so a bad
/// <c>settings.json</c> never crashes loading.
/// </summary>
public sealed class InferenceTypeJsonConverter : JsonConverter<InferenceType>
{
    public override InferenceType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return InferenceTypes.Parse(reader.GetString());
        }

        // Numbers, null, objects, … — skip the value, fall back to default.
        reader.Skip();
        return InferenceTypes.Default;
    }

    public override void Write(Utf8JsonWriter writer, InferenceType value, JsonSerializerOptions options) =>
        writer.WriteStringValue(InferenceTypes.ToPersistedValue(value));
}
