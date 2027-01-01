using LlmRpg.Core.Settings;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="InferenceBackendSelection"/>: the pure mapping
/// from inference type + environment facts to a native-load plan. No GPU
/// or native call is made — detection facts are supplied explicitly.
/// </summary>
public static class InferenceBackendSelectionTests
{
    public static void Run()
    {
        VulkanPlan();
        Cuda12Plan();
        Cuda13Plan();
        CpuPlan();
        CustomLibraryPlan();
        InvalidTypeDefaultsToVulkan();
    }

    private static void VulkanPlan()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Vulkan, 99, 13, vulkanLoaderAvailable: true);
        Checks.Equal(InferenceBackendKind.Vulkan, plan.Kind, "Vulkan -> Vulkan kind");
        Checks.Equal(InferenceType.Vulkan, plan.Requested, "Vulkan requested is preserved");
        Checks.True(!plan.UseCuda, "Vulkan plan does not use CUDA");
        Checks.True(plan.UseVulkan, "Vulkan plan uses Vulkan");
        Checks.True(plan.AllowFallback, "Vulkan plan allows CPU fallback");
        Checks.True(!plan.SkipCheck, "Vulkan plan does not skip checks");
        Checks.Equal(99, plan.EffectiveGpuLayerCount, "Vulkan keeps all layers");
        Checks.Equal("Vulkan", plan.DevicePrefix, "Vulkan device prefix");
        Checks.True(plan.ForcedCudaMajor is null, "Vulkan has no forced CUDA major");
        Checks.True(plan.Warning is null, "Vulkan with a loader has no warning");

        InferenceBackendPlan noLoader = InferenceBackendSelection.Resolve(InferenceType.Vulkan, 99, -1, vulkanLoaderAvailable: false);
        Checks.True(noLoader.Warning is not null && noLoader.Warning.Contains("no Vulkan loader", StringComparison.OrdinalIgnoreCase),
            "Vulkan without a loader warns");
        Checks.Equal(0, InferenceBackendSelection.Resolve(InferenceType.Vulkan, 0, 13, true).EffectiveGpuLayerCount,
            "explicit 0 layers is preserved for Vulkan");
    }

    private static void Cuda12Plan()
    {
        InferenceBackendPlan match = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: 12);
        Checks.Equal(InferenceBackendKind.Cuda, match.Kind, "CUDA 12 -> Cuda kind");
        Checks.Equal<int?>(12, match.ForcedCudaMajor, "CUDA 12 forces major 12");
        Checks.True(match.FallbackCudaMajor is null, "matching detection needs no fallback major");
        Checks.True(match.Warning is null, "matching detection has no warning");
        Checks.True(match.UseCuda && !match.UseVulkan, "CUDA 12 uses CUDA only");
        Checks.Equal("CUDA", match.DevicePrefix, "CUDA 12 device prefix");
        Checks.Equal(99, match.EffectiveGpuLayerCount, "CUDA 12 keeps all layers");

        InferenceBackendPlan mismatch = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: 13);
        Checks.Equal<int?>(12, mismatch.ForcedCudaMajor, "mismatched detection still forces 12 first");
        Checks.Equal<int?>(13, mismatch.FallbackCudaMajor, "detected 13 is the fallback major");
        Checks.True(mismatch.Warning is not null && mismatch.Warning.Contains("CUDA 13", StringComparison.Ordinal),
            "mismatched detection warns naming the detected major");

        InferenceBackendPlan none = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: -1);
        Checks.Equal<int?>(12, none.ForcedCudaMajor, "no detection still forces 12");
        Checks.True(none.FallbackCudaMajor is null, "no detection has no fallback major");
        Checks.True(none.Warning is not null && none.Warning.Contains("no CUDA toolkit", StringComparison.OrdinalIgnoreCase),
            "missing toolkit warns instead of silently succeeding");

        InferenceBackendPlan old = InferenceBackendSelection.Resolve(InferenceType.Cuda12, 99, detectedCudaMajor: 11);
        Checks.Equal<int?>(11, old.FallbackCudaMajor, "supported older major 11 is a fallback");
    }

    private static void Cuda13Plan()
    {
        InferenceBackendPlan match = InferenceBackendSelection.Resolve(InferenceType.Cuda13, 99, detectedCudaMajor: 13);
        Checks.Equal<int?>(13, match.ForcedCudaMajor, "CUDA 13 forces major 13");
        Checks.True(match.FallbackCudaMajor is null, "matching CUDA 13 detection needs no fallback");
        Checks.True(match.Warning is null, "matching CUDA 13 detection has no warning");

        InferenceBackendPlan mismatch = InferenceBackendSelection.Resolve(InferenceType.Cuda13, 99, detectedCudaMajor: 12);
        Checks.Equal<int?>(13, mismatch.ForcedCudaMajor, "CUDA 13 forces 13 before detected 12");
        Checks.Equal<int?>(12, mismatch.FallbackCudaMajor, "detected 12 is the fallback major");
        Checks.True(mismatch.Warning is not null && mismatch.Warning.Contains("CUDA 12", StringComparison.Ordinal),
            "CUDA 13 with a 12 toolkit warns");

        InferenceBackendPlan unsupported = InferenceBackendSelection.Resolve(InferenceType.Cuda13, 99, detectedCudaMajor: 99);
        Checks.True(unsupported.FallbackCudaMajor is null, "unsupported detected major is not a fallback");
        Checks.True(unsupported.Warning is not null && unsupported.Warning.Contains("not a supported", StringComparison.Ordinal),
            "unsupported detected major warns");
    }

    private static void CpuPlan()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(InferenceType.Cpu, 99, detectedCudaMajor: 13);
        Checks.Equal(InferenceBackendKind.Cpu, plan.Kind, "CPU -> Cpu kind");
        Checks.Equal(0, plan.EffectiveGpuLayerCount, "CPU forces 0 layers even when 99 was requested");
        Checks.True(!plan.UseCuda && !plan.UseVulkan, "CPU uses neither GPU backend");
        Checks.True(plan.DevicePrefix is null, "CPU has no device prefix");
        Checks.True(plan.Warning is null, "CPU plan has no warning");
    }

    private static void CustomLibraryPlan()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve(
            InferenceType.Cuda13, 99, detectedCudaMajor: 13, hasCustomLibrary: true);
        Checks.Equal(InferenceBackendKind.CustomLibrary, plan.Kind, "custom library overrides the inference type");
        Checks.True(!plan.UseCuda && !plan.UseVulkan, "custom library plan enables neither GPU backend");
        Checks.True(plan.ForcedCudaMajor is null, "custom library has no forced CUDA major");
    }

    private static void InvalidTypeDefaultsToVulkan()
    {
        InferenceBackendPlan plan = InferenceBackendSelection.Resolve((InferenceType)99, 99, detectedCudaMajor: 12);
        Checks.Equal(InferenceType.Vulkan, plan.Requested, "undefined inference type normalizes to Vulkan");
        Checks.Equal(InferenceBackendKind.Vulkan, plan.Kind, "undefined inference type plans Vulkan");
        Checks.Equal("Vulkan", plan.DevicePrefix, "undefined inference type uses the Vulkan prefix");
    }
}
