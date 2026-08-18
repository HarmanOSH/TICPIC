using System.Runtime.InteropServices;
using Ticpic.App.Models;

namespace Ticpic.App.Services;

internal static class DxgiDisplays
{
    public readonly record struct Output(int Adapter, int Index, uint VendorId, string Name, int Left, int Top, int Right, int Bottom)
    {
        public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    }

    public static Output? Find(RecordingRegion region)
    {
        var x = region.X + region.Width / 2;
        var y = region.Y + region.Height / 2;
        var outputs = List();
        foreach (var output in outputs)
        {
            if (output.Contains(x, y))
                return output;
        }

        return outputs.Count > 0 ? outputs[0] : null;
    }

    public static IReadOnlyList<Output> List()
    {
        var result = new List<Output>();
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            var hr = CreateDXGIFactory1(ref iid, out var factory);
            if (hr < 0 || factory == null)
                return result;

            for (uint a = 0; factory.EnumAdapters(a, out var adapter) >= 0 && adapter != null; a++)
            {
                adapter.GetDesc(out var adapterDesc);
                for (uint o = 0; adapter.EnumOutputs(o, out var output) >= 0 && output != null; o++)
                {
                    output.GetDesc(out var desc);
                    if (desc.AttachedToDesktop != 0)
                    {
                        result.Add(new Output(
                            (int)a,
                            (int)o,
                            adapterDesc.VendorId,
                            adapterDesc.Description.Trim(),
                            desc.DesktopCoordinates.Left,
                            desc.DesktopCoordinates.Top,
                            desc.DesktopCoordinates.Right,
                            desc.DesktopCoordinates.Bottom));
                    }
                    Marshal.ReleaseComObject(output);
                }
                Marshal.ReleaseComObject(adapter);
            }
            Marshal.ReleaseComObject(factory);
        }
        catch (Exception ex)
        {
            SessionLog.Write("DXGI: " + ex.Message);
        }

        return result;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 factory);

    [ComImport]
    [Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        void SetPrivateData(in Guid name, uint size, IntPtr data);
        void SetPrivateDataInterface(in Guid name, [MarshalAs(UnmanagedType.IUnknown)] object unk);
        void GetPrivateData(in Guid name, ref uint size, IntPtr data);
        void GetParent(in Guid riid, out IntPtr parent);
        [PreserveSig] int EnumAdapters(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter adapter);
    }

    [ComImport]
    [Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter
    {
        void SetPrivateData(in Guid name, uint size, IntPtr data);
        void SetPrivateDataInterface(in Guid name, [MarshalAs(UnmanagedType.IUnknown)] object unk);
        void GetPrivateData(in Guid name, ref uint size, IntPtr data);
        void GetParent(in Guid riid, out IntPtr parent);
        [PreserveSig] int EnumOutputs(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIOutput output);
        void GetDesc(out DXGI_ADAPTER_DESC desc);
    }

    [ComImport]
    [Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput
    {
        void SetPrivateData(in Guid name, uint size, IntPtr data);
        void SetPrivateDataInterface(in Guid name, [MarshalAs(UnmanagedType.IUnknown)] object unk);
        void GetPrivateData(in Guid name, ref uint size, IntPtr data);
        void GetParent(in Guid riid, out IntPtr parent);
        void GetDesc(out DXGI_OUTPUT_DESC desc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public uint Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }
}
