namespace LlmRpg.Core.Settings;

/// <summary>Which native-library family the in-process backend should load.</summary>
public enum InferenceBackendKind
{
    /// <summary>An explicit <c>LLMRPG_NATIVE</c> library path (<c>WithLibrary</c>); inference type is ignored.</summary>
    CustomLibrary,

    /// <summary>Vulkan natives (<c>runtimes/&lt;rid&gt;/native/vulkan/</c>).</summary>
    Vulkan,

    /// <summary>CUDA natives (<c>runtimes/&lt;rid&gt;/native/cuda&lt;major&gt;/</c>).</summary>
    Cuda,

    /// <summary>CPU/AVX natives only.</summary>
    Cpu,
}

/// <summary>
/// Pure, headless-testable decision for the one-per-process native backend
/// load. <see cref="InferenceBackendSelection.Resolve"/> maps an
/// <see cref="InferenceType"/> plus environment facts (detected CUDA
/// toolkit major, Vulkan loader presence) to a plan; the Inference layer
/// (<c>InferenceBackendSelectingPolicy</c>) translates the plan into
/// LLamaSharp <c>INativeLibrary</c> candidates. No GPU or native call is
/// made here.
/// </summary>
public sealed record InferenceBackendPlan(
    InferenceBackendKind Kind,
    InferenceType Requested,
    int? ForcedCudaMajor,
    int? FallbackCudaMajor,
    bool UseCuda,
    bool UseVulkan,
    bool AllowFallback,
    bool SkipCheck,
    int EffectiveGpuLayerCount,
    string? DevicePrefix,
    string? Warning);

/// <summary>
/// Decision logic for backend-selected native loading at campaign creation.
/// This is the single mapping from the persisted/session/env-resolved
/// inference type to native candidates; see <c>RaonRuntimeConfig</c> for
/// the env-vs-persisted precedence that produces the
/// <paramref name="requested"/> type, and
/// <c>InProcessRaonBackend.EnsureNativeLibraryConfigured</c> for the
/// choke point that applies the plan once per process.
/// </summary>
public static class InferenceBackendSelection
{
    /// <summary>Sentinel for "no CUDA toolkit detected" (mirrors LLamaSharp's <c>SystemInfo</c>).</summary>
    public const int UnknownCudaMajor = -1;

    /// <summary>CUDA majors LLamaSharp 1.1.2 ships native folders for.</summary>
    private static readonly int[] SupportedCudaMajors = [11, 12, 13];

    /// <summary>The forced CUDA major for <paramref name="type"/> (12/13), else null.</summary>
    public static int? CudaMajorFor(InferenceType type) => type switch
    {
        InferenceType.Cuda12 => 12,
        InferenceType.Cuda13 => 13,
        _ => null,
    };

    /// <summary>
    /// ggml device-name prefix for <paramref name="type"/> (<c>"Vulkan"</c> /
    /// <c>"CUDA"</c>), or null when no device enumeration applies (CPU /
    /// custom library). Used by the in-process backend's per-device
    /// attempts; the persisted Vulkan pin only ever applies to Vulkan.
    /// </summary>
    public static string? DevicePrefixFor(InferenceType type) => InferenceTypes.Normalize(type) switch
    {
        InferenceType.Vulkan => "Vulkan",
        InferenceType.Cuda12 or InferenceType.Cuda13 => "CUDA",
        _ => null,
    };

    /// <summary>
    /// Resolves the native-load plan. Undefined <paramref name="requested"/>
    /// values normalize to Vulkan (the default). A custom library
    /// (<paramref name="hasCustomLibrary"/>) overrides every other input.
    /// CPU forces <c>EffectiveGpuLayerCount</c> to 0; GPU types preserve
    /// the caller's layer count (0 stays 0 — explicit CPU-layer offload).
    /// For CUDA, the selected major is tried first and, when the detected
    /// toolkit reports a different supported major, that detected major is
    /// the fallback before the CPU/AVX candidates; a missing or
    /// unsupported detection is reported via <c>Warning</c>, never silently
    /// treated as a match.
    /// </summary>
    /// <param name="detectedCudaMajor">Detected CUDA toolkit major, or <see cref="UnknownCudaMajor"/> (-1) when none was detected.</param>
    /// <param name="vulkanLoaderAvailable">True when a Vulkan loader was detected.</param>
    public static InferenceBackendPlan Resolve(
        InferenceType requested,
        int gpuLayerCount,
        int detectedCudaMajor = UnknownCudaMajor,
        bool vulkanLoaderAvailable = true,
        bool hasCustomLibrary = false)
    {
        InferenceType type = InferenceTypes.Normalize(requested);

        if (hasCustomLibrary)
        {
            return new InferenceBackendPlan(
                InferenceBackendKind.CustomLibrary,
                type,
                ForcedCudaMajor: null,
                FallbackCudaMajor: null,
                UseCuda: false,
                UseVulkan: false,
                AllowFallback: false,
                SkipCheck: false,
                EffectiveGpuLayerCount: gpuLayerCount <= 0 ? 0 : gpuLayerCount,
                DevicePrefix: null,
                Warning: null);
        }

        int effectiveLayers = type == InferenceType.Cpu ? 0 : (gpuLayerCount <= 0 ? 0 : gpuLayerCount);

        return type switch
        {
            InferenceType.Vulkan => new InferenceBackendPlan(
                InferenceBackendKind.Vulkan,
                type,
                ForcedCudaMajor: null,
                FallbackCudaMajor: null,
                UseCuda: false,
                UseVulkan: true,
                AllowFallback: true,
                SkipCheck: false,
                EffectiveGpuLayerCount: effectiveLayers,
                DevicePrefix: DevicePrefixFor(type),
                Warning: vulkanLoaderAvailable
                    ? null
                    : "Vulkan selected but no Vulkan loader was detected; the Vulkan candidate will be skipped and CPU/AVX natives will be used instead."),
            InferenceType.Cuda12 or InferenceType.Cuda13 => ResolveCuda(type, effectiveLayers, detectedCudaMajor),
            _ => new InferenceBackendPlan(
                InferenceBackendKind.Cpu,
                InferenceType.Cpu,
                ForcedCudaMajor: null,
                FallbackCudaMajor: null,
                UseCuda: false,
                UseVulkan: false,
                AllowFallback: true,
                SkipCheck: false,
                EffectiveGpuLayerCount: 0,
                DevicePrefix: null,
                Warning: null),
        };
    }

    private static InferenceBackendPlan ResolveCuda(InferenceType type, int effectiveLayers, int detectedCudaMajor)
    {
        int forced = CudaMajorFor(type)!.Value;
        int? fallback = detectedCudaMajor is not UnknownCudaMajor
            && detectedCudaMajor != forced
            && SupportedCudaMajors.Contains(detectedCudaMajor)
            ? detectedCudaMajor
            : null;

        string? warning = detectedCudaMajor switch
        {
            UnknownCudaMajor => $"CUDA {forced} selected but no CUDA toolkit was detected (no version.json / CUDA_VERSION). " +
                $"The cuda{forced}/ natives will be tried first, then CPU/AVX natives; install the CUDA {forced} toolkit " +
                "(cudart/cublas) and an NVIDIA driver for GPU offload.",
            _ when detectedCudaMajor == forced => null,
            _ when fallback is not null => $"CUDA {forced} selected but the detected CUDA toolkit is CUDA {detectedCudaMajor}. " +
                $"cuda{forced}/ will be tried first, then the detected cuda{detectedCudaMajor}/, then CPU/AVX natives.",
            _ => $"CUDA {forced} selected but the detected CUDA toolkit major ({detectedCudaMajor}) is not a supported LLamaSharp backend (11, 12, 13). " +
                $"cuda{forced}/ will be tried first, then CPU/AVX natives.",
        };

        return new InferenceBackendPlan(
            InferenceBackendKind.Cuda,
            type,
            ForcedCudaMajor: forced,
            FallbackCudaMajor: fallback,
            UseCuda: true,
            UseVulkan: false,
            AllowFallback: true,
            SkipCheck: false,
            EffectiveGpuLayerCount: effectiveLayers,
            DevicePrefix: DevicePrefixFor(type),
            Warning: warning);
    }
}
