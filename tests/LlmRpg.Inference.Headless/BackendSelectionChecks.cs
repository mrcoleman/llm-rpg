using System.Runtime.InteropServices;
using LLama.Abstractions;
using LLama.Native;
using LlmRpg.Core.Settings;

namespace LlmRpg.Inference.Headless;

/// <summary>
/// Headless checks for <see cref="InferenceBackendSelectingPolicy"/>:
/// with synthetic <see cref="SystemInfo"/> facts, the candidate order
/// and the <c>Prepare</c> paths must force <c>cuda12/</c> / <c>cuda13/</c>
/// per the plan, fall back to the detected major, then to CPU/AVX.
/// No native library is loaded — only candidate descriptors are
/// inspected. Run with <c>--backend-selection</c>.
/// </summary>
public static class BackendSelectionChecks
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;
        Console.WriteLine("[backend-selection] InferenceBackendSelectingPolicy checks (no native load)");

        Cuda12Forces12BeforeDetected13();
        Cuda13Forces13WithNoDetection();
        Cuda12MatchingDetectionHasSingleCudaCandidate();
        VulkanFirstThenAvx();
        CpuHasNoGpuCandidates();
        AvxDescendingOrder();

        Console.WriteLine(_failures == 0
            ? "[backend-selection] OK"
            : $"[backend-selection] {_failures} failure(s).");
        return _failures == 0 ? 0 : 1;
    }

    private static void Cuda12Forces12BeforeDetected13()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: 13);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, 13, null));

        Check(candidates.Count >= 3, "CUDA 12 plan yields at least forced, fallback and AVX candidates");
        Check(candidates[0] is NativeLibraryWithCuda, "first CUDA 12 candidate is a CUDA library");
        Check(FirstPath(candidates[0]).Contains("/native/cuda12/", StringComparison.Ordinal),
            $"first candidate path is cuda12/ (got {FirstPath(candidates[0])})");
        Check(candidates[1] is NativeLibraryWithCuda, "second candidate is the detected CUDA library");
        Check(FirstPath(candidates[1]).Contains("/native/cuda13/", StringComparison.Ordinal),
            $"second candidate path is cuda13/ (got {FirstPath(candidates[1])})");
        Check(candidates[2] is NativeLibraryWithAvx, "CUDA candidates are followed by CPU/AVX");
        Check(candidates.All(c => c is not NativeLibraryWithVulkan), "CUDA plan yields no Vulkan candidate");
    }

    private static void Cuda13Forces13WithNoDetection()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cuda13, 99, detectedCudaMajor: -1);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, -1, null));

        Check(candidates[0] is NativeLibraryWithCuda, "first CUDA 13 candidate is a CUDA library");
        Check(FirstPath(candidates[0]).Contains("/native/cuda13/", StringComparison.Ordinal),
            $"first candidate path is cuda13/ (got {FirstPath(candidates[0])})");
        Check(candidates.Count(c => c is NativeLibraryWithCuda) == 1,
            "no detection yields exactly one CUDA candidate (forced 13 only)");
        Check(candidates[1] is NativeLibraryWithAvx, "forced CUDA 13 is followed by CPU/AVX fallback");
    }

    private static void Cuda12MatchingDetectionHasSingleCudaCandidate()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: 12);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, 12, null));

        Check(candidates.Count(c => c is NativeLibraryWithCuda) == 1,
            "matching detection yields a single CUDA candidate");
        Check(FirstPath(candidates[0]).Contains("/native/cuda12/", StringComparison.Ordinal),
            "matching candidate path is cuda12/");
    }

    private static void VulkanFirstThenAvx()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Vulkan, 99, 13, vulkanLoaderAvailable: true);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, 13, "1.3.280"));

        Check(candidates[0] is NativeLibraryWithVulkan, "first Vulkan candidate is a Vulkan library");
        Check(FirstPath(candidates[0]).Contains("/native/vulkan/", StringComparison.Ordinal),
            $"Vulkan candidate path is vulkan/ (got {FirstPath(candidates[0])})");
        Check(candidates[1] is NativeLibraryWithAvx, "Vulkan candidate is followed by CPU/AVX");
        Check(candidates.All(c => c is not NativeLibraryWithCuda), "Vulkan plan yields no CUDA candidate");
    }

    private static void CpuHasNoGpuCandidates()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cpu, 99, 13);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, 13, "1.3.280"));

        Check(candidates[0] is NativeLibraryWithAvx, "CPU plan starts with an AVX candidate");
        Check(candidates.All(c => c is not NativeLibraryWithCuda && c is not NativeLibraryWithVulkan),
            "CPU plan yields no GPU candidates");
    }

    private static void AvxDescendingOrder()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cpu, 0, -1);
        List<INativeLibrary> candidates = Apply(plan, new SystemInfo(OSPlatform.Linux, -1, null));

        var paths = candidates.OfType<NativeLibraryWithAvx>().Select(FirstPath).ToList();
        Check(paths.Count >= 2, "AVX fallback yields multiple levels");
        Check(paths[0].Contains("/native/avx512/", StringComparison.Ordinal),
            $"first AVX path is avx512/ (got {paths[0]})");
        Check(paths[^1].Contains("/native/noavx/", StringComparison.Ordinal),
            $"last AVX path is noavx/ (got {paths[^1]})");
    }

    private static List<INativeLibrary> Apply(InferenceBackendPlan plan, SystemInfo systemInfo)
    {
        var description = new NativeLibraryConfig.Description(
            null, NativeLibraryName.LLama, plan.UseCuda, plan.UseVulkan,
            AvxLevel.Avx512, plan.AllowFallback, plan.SkipCheck, []);
        return new InferenceBackendSelectingPolicy(plan)
            .Apply(description, systemInfo, null)
            .ToList();
    }

    private static string FirstPath(INativeLibrary candidate) =>
        candidate.Prepare(new SystemInfo(OSPlatform.Linux, 13, "1.3.280"), null).FirstOrDefault() ?? "(no path)";

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            _failures++;
            Console.WriteLine($"[FAIL] {what}");
        }
    }
}
