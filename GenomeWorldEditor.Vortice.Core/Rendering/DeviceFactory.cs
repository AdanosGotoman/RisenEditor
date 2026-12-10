using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>
/// Responsible for creating the Direct3D 11 hardware device, device context,
/// and selecting the best available GPU adapter.
/// </summary>
public static class DeviceFactory
{
    // Feature levels this application supports, in descending preference order.
    private static readonly FeatureLevel[] SupportedFeatureLevels =
    [
        FeatureLevel.Level_12_1,
        FeatureLevel.Level_12_0,
        FeatureLevel.Level_11_1,
        FeatureLevel.Level_11_0,
        FeatureLevel.Level_10_1,
        FeatureLevel.Level_10_0,
        FeatureLevel.Level_9_3,
        FeatureLevel.Level_9_2,
        FeatureLevel.Level_9_1,
    ];

    /// <summary>
    /// Creates a hardware-accelerated Direct3D 11 device.
    /// Falls back to WARP (software) if no hardware device is available.
    /// </summary>
    /// <returns>A <see cref="DeviceCreationResult"/> with the device and metadata.</returns>
    /// <exception cref="InvalidOperationException">Thrown when neither hardware nor WARP device can be created.</exception>
    public static DeviceCreationResult CreateHardwareDevice()
    {
        var deviceCreationFlags = BuildCreationFlags();

        CreateDeviceAndContext(deviceCreationFlags, out var tempDevice, out var tempContext, out var featureLevel);

        // Promote to Device1 / DeviceContext1 interfaces
        var device = tempDevice.QueryInterface<ID3D11Device1>();
        var deviceContext = tempContext.QueryInterface<ID3D11DeviceContext1>();
        tempDevice.Dispose();
        tempContext.Dispose();

        // Collect human-readable adapter info
        using var adapter = GetHardwareAdapter();
        var (adapterName, resolution) = ReadAdapterInfo(adapter);

        return new DeviceCreationResult
        {
            Device = device,
            DeviceContext = deviceContext,
            FeatureLevel = featureLevel,
            AdapterName = adapterName,
            Resolution = resolution,
        };
    }

    private static DeviceCreationFlags BuildCreationFlags()
    {
        // BGRA support is required for Direct2D interop
        var flags = DeviceCreationFlags.BgraSupport;

#if DEBUG
        if (D3D11.SdkLayersAvailable())
        {
            flags |= DeviceCreationFlags.Debug;
        }
#endif
        return flags;
    }

    private static void CreateDeviceAndContext(
        DeviceCreationFlags flags,
        out ID3D11Device tempDevice,
        out ID3D11DeviceContext tempContext,
        out FeatureLevel featureLevel)
    {
        // First attempt: hardware device
        if (D3D11.D3D11CreateDevice(
                null, DriverType.Hardware, flags, SupportedFeatureLevels,
                out tempDevice, out featureLevel, out tempContext).Success)
        {
            return;
        }

        // Fallback: WARP software device
        D3D11.D3D11CreateDevice(
                null, DriverType.Warp, flags, SupportedFeatureLevels,
                out tempDevice, out featureLevel, out tempContext)
            .CheckError();
    }

    private static (string adapterName, string resolution) ReadAdapterInfo(IDXGIAdapter1? adapter)
    {
        if (adapter is null)
        {
            return ("<unknown adapter>", "<unknown resolution>");
        }

        var adapterName = adapter.Description1.Description;

        var resolution = "<not available>";
        if (adapter.EnumOutputs(0, out IDXGIOutput output).Success)
        {
            var coords = output.Description.DesktopCoordinates;
            resolution = $"{coords.Right} x {coords.Bottom}";
            output.Dispose();
        }

        return (adapterName, resolution);
    }

    /// <summary>
    /// Enumerates adapters and returns the highest-performance non-software GPU.
    /// Returns <c>null</c> if no suitable adapter is found.
    /// </summary>
    private static IDXGIAdapter1? GetHardwareAdapter()
    {
        DXGI.CreateDXGIFactory1<IDXGIFactory6>(out var factory6);

        using (factory6)
        {
            if (factory6 is null)
            {
                return null;
            }

            // Prefer high-performance GPU (e.g. discrete over integrated)
            for (uint i = 0; factory6.EnumAdapterByGpuPreference<IDXGIAdapter1>(i, GpuPreference.HighPerformance, out var adapter).Success && adapter is not null; i++)
            {
                if (IsSoftwareAdapter(adapter))
                {
                    adapter.Dispose();
                    continue;
                }

                return adapter;
            }

            // Fallback: enumerate without GPU preference
            for (uint i = 0; factory6.EnumAdapters1(i, out var adapter).Success && adapter is not null; i++)
            {
                if (IsSoftwareAdapter(adapter))
                {
                    adapter.Dispose();
                    continue;
                }

                return adapter;
            }
        }

        return null;
    }

    private static bool IsSoftwareAdapter(IDXGIAdapter1 adapter)
        => (adapter.Description1.Flags & AdapterFlags.Software) != AdapterFlags.None;
}
