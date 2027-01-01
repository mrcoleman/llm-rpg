using System.Runtime.InteropServices;
using System.Text;

namespace LlmRpg.Core.Settings;

/// <summary>One Vulkan physical device, as llama.cpp names it.</summary>
/// <param name="Id">The <c>Vulkan&lt;index&gt;</c> id passed to
/// <c>ModelParams.Devices</c> / <c>llama-server --device</c>; the index is
/// the position in <c>vkEnumeratePhysicalDevices</c> order, which is the
/// same enumeration llama.cpp's Vulkan backend uses.</param>
/// <param name="Name">The driver-reported device name (e.g.
/// <c>"NVIDIA GeForce RTX 5060 Ti"</c>); falls back to <paramref name="Id"/>
/// when the driver reports none.</param>
public sealed record VulkanDeviceInfo(string Id, string Name);

/// <summary>
/// Enumerates Vulkan physical devices through the Vulkan loader
/// (<c>vulkan-1.dll</c> / <c>libvulkan.so.1</c>) so the settings screen can
/// offer a GPU picker without loading the llama.cpp native library.
/// </summary>
/// <remarks>
/// Never throws: a missing loader, a failed instance creation, or any
/// native error yields an empty list, and the picker falls back to
/// CPU-only / Auto. The ids produced here are the ones the inference
/// backends pin via <c>RaonOptions.VulkanDeviceName</c> (in-process)
/// and <c>--device</c> (sidecar).
/// </remarks>
public static class VulkanDeviceDiscovery
{
    /// <summary>The llama.cpp device id for a physical-device index.</summary>
    public static string DeviceIdForIndex(int index) => $"Vulkan{index}";

    /// <summary>
    /// Lists the machine's Vulkan physical devices in enumeration order.
    /// Returns an empty list when Vulkan is unavailable.
    /// </summary>
    public static IReadOnlyList<VulkanDeviceInfo> Enumerate()
    {
        var devices = new List<VulkanDeviceInfo>();
        IntPtr library = IntPtr.Zero;
        nint instance = 0;
        try
        {
            library = LoadVulkanLibrary();
            if (library == IntPtr.Zero)
            {
                return devices;
            }

            var createInstance = GetDelegate<CreateInstanceDelegate>(library, "vkCreateInstance");
            var enumerateDevices = GetDelegate<EnumeratePhysicalDevicesDelegate>(library, "vkEnumeratePhysicalDevices");
            var getProperties = GetDelegate<GetPhysicalDevicePropertiesDelegate>(library, "vkGetPhysicalDeviceProperties");
            if (createInstance is null || enumerateDevices is null || getProperties is null)
            {
                return devices;
            }

            if (!TryCreateInstance(createInstance, out instance))
            {
                return devices;
            }

            uint count = 0;
            if (enumerateDevices(instance, ref count, null) != 0 || count == 0)
            {
                return devices;
            }

            var handles = new nint[count];
            if (enumerateDevices(instance, ref count, handles) != 0)
            {
                return devices;
            }

            for (int i = 0; i < count; i++)
            {
                if (handles[i] == 0)
                {
                    continue;
                }

                string id = DeviceIdForIndex(i);
                devices.Add(new VulkanDeviceInfo(id, ReadDeviceName(getProperties, handles[i]) ?? id));
            }

            return devices;
        }
        catch
        {
            // Enumeration is best-effort: any native failure means "no list".
            return devices.Count > 0 ? devices : [];
        }
        finally
        {
            if (instance != 0)
            {
                try
                {
                    GetDelegate<DestroyInstanceDelegate>(library, "vkDestroyInstance")?.Invoke(instance, IntPtr.Zero);
                }
                catch
                {
                    // Best-effort teardown.
                }
            }

            if (library != IntPtr.Zero)
            {
                try
                {
                    NativeLibrary.Free(library);
                }
                catch
                {
                    // Best-effort teardown.
                }
            }
        }
    }

    private static IntPtr LoadVulkanLibrary()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? ["vulkan-1.dll"]
            : OperatingSystem.IsLinux()
                ? ["libvulkan.so.1", "libvulkan.so"]
                : ["libvulkan.1.dylib", "libvulkan.dylib"];
        foreach (string candidate in candidates)
        {
            try
            {
                if (NativeLibrary.TryLoad(candidate, out IntPtr handle))
                {
                    return handle;
                }
            }
            catch
            {
                // Try the next candidate.
            }
        }

        return IntPtr.Zero;
    }

    private static T? GetDelegate<T>(IntPtr library, string name) where T : Delegate
    {
        try
        {
            return NativeLibrary.GetExport(library, name) is nint address and not 0
                ? Marshal.GetDelegateForFunctionPointer<T>(address)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryCreateInstance(CreateInstanceDelegate createInstance, out nint instance)
    {
        instance = 0;
        IntPtr applicationName = Marshal.StringToHGlobalAnsi("llm-rpg");
        IntPtr engineName = Marshal.StringToHGlobalAnsi("llm-rpg");
        IntPtr appInfoPtr = IntPtr.Zero;
        IntPtr createInfoPtr = IntPtr.Zero;
        try
        {
            var appInfo = new VkApplicationInfo
            {
                SType = 0, // VK_STRUCTURE_TYPE_APPLICATION_INFO
                PNext = IntPtr.Zero,
                PApplicationName = applicationName,
                ApplicationVersion = 0,
                PEngineName = engineName,
                EngineVersion = 0,
                ApiVersion = 4_194_304, // VK_MAKE_VERSION(1, 0, 0) = (1 << 22)
            };
            var createInfo = new VkInstanceCreateInfo
            {
                SType = 1, // VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO
                PNext = IntPtr.Zero,
                Flags = 0,
                PApplicationInfo = IntPtr.Zero, // patched below
                EnabledLayerCount = 0,
                PpEnabledLayerNames = IntPtr.Zero,
                EnabledExtensionCount = 0,
                PpEnabledExtensionNames = IntPtr.Zero,
            };
            appInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<VkApplicationInfo>());
            Marshal.StructureToPtr(appInfo, appInfoPtr, fDeleteOld: false);
            createInfo.PApplicationInfo = appInfoPtr;
            createInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<VkInstanceCreateInfo>());
            Marshal.StructureToPtr(createInfo, createInfoPtr, fDeleteOld: false);
            return createInstance(createInfoPtr, IntPtr.Zero, ref instance) == 0 && instance != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (appInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(appInfoPtr);
            }

            if (createInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(createInfoPtr);
            }

            Marshal.FreeHGlobal(applicationName);
            Marshal.FreeHGlobal(engineName);
        }
    }

    private static string? ReadDeviceName(GetPhysicalDevicePropertiesDelegate getProperties, nint device)
    {
        // VkPhysicalDeviceProperties: apiVersion, driverVersion,
        // vendorID, deviceID, deviceType (5 × uint32), then
        // deviceName[256] at byte offset 20. Allocate generously so a
        // future struct tail is never read past.
        const int deviceNameOffset = 20;
        const int deviceNameLength = 256;
        IntPtr buffer = Marshal.AllocHGlobal(4096);
        try
        {
            getProperties(device, buffer);
            var bytes = new byte[deviceNameLength];
            Marshal.Copy(buffer + deviceNameOffset, bytes, 0, deviceNameLength);
            int length = Array.IndexOf(bytes, (byte)0);
            if (length <= 0)
            {
                return null;
            }

            string name = Encoding.UTF8.GetString(bytes, 0, length).Trim();
            return name.Length > 0 ? name : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private delegate int CreateInstanceDelegate(IntPtr createInfo, IntPtr allocator, ref nint instance);

    private delegate int EnumeratePhysicalDevicesDelegate(nint instance, ref uint physicalDeviceCount, nint[]? physicalDevices);

    private delegate void GetPhysicalDevicePropertiesDelegate(nint device, IntPtr properties);

    private delegate void DestroyInstanceDelegate(nint instance, IntPtr allocator);

    [StructLayout(LayoutKind.Sequential)]
    private struct VkApplicationInfo
    {
        public uint SType;
        public IntPtr PNext;
        public IntPtr PApplicationName;
        public uint ApplicationVersion;
        public IntPtr PEngineName;
        public uint EngineVersion;
        public uint ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkInstanceCreateInfo
    {
        public uint SType;
        public IntPtr PNext;
        public uint Flags;
        public IntPtr PApplicationInfo;
        public uint EnabledLayerCount;
        public IntPtr PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public IntPtr PpEnabledExtensionNames;
    }
}
