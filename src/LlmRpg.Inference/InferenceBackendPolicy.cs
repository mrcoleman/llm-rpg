using System.Runtime.InteropServices;
using LLama.Abstractions;
using LLama.Native;
using LlmRpg.Core.Settings;

namespace LlmRpg.Inference;

/// <summary>
/// LLamaSharp selecting policy driven by an
/// <see cref="InferenceBackendPlan"/> (see
/// <see cref="InferenceBackendSelection"/>). Mirrors
/// <see cref="DefaultNativeLibrarySelectingPolicy"/> except that a CUDA
/// selection yields <see cref="NativeLibraryWithCuda"/> pinned to the
/// selected major (<c>cuda12/</c> or <c>cuda13/</c>) instead of the
/// detected toolkit major — <see cref="NativeLibraryWithCuda.Prepare"/>
/// takes the major from its constructor and ignores
/// <see cref="SystemInfo.CudaMajorVersion"/> when it is not -1, which is
/// the only public hook LLamaSharp 1.1.2 offers for a 12-vs-13 choice.
/// Candidate order for CUDA: selected major, then the detected major
/// (when different and supported), then CPU/AVX descending, then the
/// macOS fallback. Vulkan and CPU use the default candidate shapes.
/// </summary>
/// <remarks>
/// The policy is applied once per process (see
/// <c>InProcessRaonBackend.EnsureNativeLibraryConfigured</c>); a failed
/// first candidate falls through to the next in
/// <c>NativeLibraryUtils.TryLoadLibrary</c>, and the in-process backend
/// additionally retries model load with GPU layers dropped to 0.
/// </remarks>
public sealed class InferenceBackendSelectingPolicy : INativeLibrarySelectingPolicy
{
    private readonly InferenceBackendPlan _plan;

    public InferenceBackendSelectingPolicy(InferenceBackendPlan plan)
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
    }

    public IEnumerable<INativeLibrary> Apply(
        NativeLibraryConfig.Description description,
        SystemInfo systemInfo,
        NativeLogConfig.LLamaLogCallback? logCallback)
    {
        if (!string.IsNullOrEmpty(description.Path))
        {
            yield return new NativeLibraryFromPath(description.Path);
            yield break;
        }

        if (_plan.Warning is not null)
        {
            logCallback?.Invoke(LLamaLogLevel.Warning, _plan.Warning + "\n");
        }

        switch (_plan.Kind)
        {
            case InferenceBackendKind.Cuda:
                // Forced major first — this is what makes CUDA 12 and
                // CUDA 13 distinct, independent of toolkit detection.
                if (_plan.ForcedCudaMajor is int forced)
                {
                    yield return new NativeLibraryWithCuda(
                        forced, description.Library, description.AvxLevel, description.SkipCheck);
                }

                if (_plan.FallbackCudaMajor is int fallback && fallback != _plan.ForcedCudaMajor)
                {
                    yield return new NativeLibraryWithCuda(
                        fallback, description.Library, description.AvxLevel, description.SkipCheck);
                }

                break;

            case InferenceBackendKind.Vulkan:
                yield return new NativeLibraryWithVulkan(
                    systemInfo.VulkanVersion, description.Library, description.AvxLevel, description.SkipCheck);
                break;

            case InferenceBackendKind.Cpu:
            case InferenceBackendKind.CustomLibrary:
                // CPU-only: no GPU candidates at all.
                break;
        }

        foreach (INativeLibrary candidate in AvxFallbacks(description))
        {
            yield return candidate;
        }

        if (systemInfo.OSPlatform == OSPlatform.OSX || description.AllowFallback)
        {
            yield return new NativeLibraryWithMacOrFallback(description.Library);
        }
    }

    /// <summary>
    /// CPU/AVX candidates, highest supported AVX level first, mirroring
    /// the default policy: all levels at or below the description's
    /// preferred level when fallback is allowed, else the preferred
    /// level only.
    /// </summary>
    private static IEnumerable<INativeLibrary> AvxFallbacks(NativeLibraryConfig.Description description)
    {
        if (!description.AllowFallback)
        {
            yield return new NativeLibraryWithAvx(description.Library, description.AvxLevel, description.SkipCheck);
            yield break;
        }

        if (description.AvxLevel >= AvxLevel.Avx512)
        {
            yield return new NativeLibraryWithAvx(description.Library, AvxLevel.Avx512, description.SkipCheck);
        }

        if (description.AvxLevel >= AvxLevel.Avx2)
        {
            yield return new NativeLibraryWithAvx(description.Library, AvxLevel.Avx2, description.SkipCheck);
        }

        if (description.AvxLevel >= AvxLevel.Avx)
        {
            yield return new NativeLibraryWithAvx(description.Library, AvxLevel.Avx, description.SkipCheck);
        }

        yield return new NativeLibraryWithAvx(description.Library, AvxLevel.None, description.SkipCheck);
    }
}
