using Vortice.DXGI;

namespace Vision.Desktop.Gpu;

/// <summary>
/// Picks the high-performance GPU. On hybrid laptops DXGI adapter 0 is usually the
/// integrated GPU, so DirectML and the crow renderer would otherwise run on it.
/// </summary>
public static class GpuAdapters
{
    private static readonly Lazy<(int Index, string Name)> HighPerformance = new(Find);

    /// <summary>Index in IDXGIFactory1.EnumAdapters1 order (what DirectML's device_id expects).</summary>
    public static int HighPerformanceIndex => HighPerformance.Value.Index;

    public static string HighPerformanceName => HighPerformance.Value.Name;

    /// <summary>Creates the high-performance adapter, or null to let D3D pick the default.</summary>
    public static IDXGIAdapter1? CreateHighPerformanceAdapter()
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            return factory.EnumAdapters1((uint)HighPerformanceIndex, out var adapter).Success ? adapter : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (int Index, string Name) Find()
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory6>();
            if (factory.EnumAdapterByGpuPreference(0, GpuPreference.HighPerformance, out IDXGIAdapter1? preferred).Failure || preferred is null)
                return (0, string.Empty);

            using (preferred)
            {
                var wanted = preferred.Description1;
                if ((wanted.Flags & AdapterFlags.Software) != 0)
                    return (0, string.Empty);

                for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
                {
                    using (adapter)
                    {
                        var luid = adapter.Description1.Luid;
                        if (luid.LowPart == wanted.Luid.LowPart && luid.HighPart == wanted.Luid.HighPart)
                            return ((int)i, wanted.Description);
                    }
                }
            }
        }
        catch (Exception)
        {
        }

        return (0, string.Empty);
    }
}
