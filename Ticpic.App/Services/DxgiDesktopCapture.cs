using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Ticpic.App.Models;
using Ticpic.App.Native;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using MapFlags = Vortice.Direct3D11.MapFlags;

namespace Ticpic.App.Services;

internal sealed class DxgiDesktopCapture : IDisposable
{
    private DxgiDesktopCapture(
        IDXGIFactory1 factory,
        IDXGIAdapter1 adapter,
        IDXGIOutput output,
        IDXGIOutput1 output1,
        ID3D11Device device,
        ID3D11DeviceContext context,
        IDXGIOutputDuplication duplication,
        ID3D11Texture2D staging,
        Box crop,
        int width,
        int height,
        int regionX,
        int regionY,
        string gpuName)
    {
        _factory = factory;
        _adapter = adapter;
        _output = output;
        _output1 = output1;
        _device = device;
        _context = context;
        _duplication = duplication;
        _staging = staging;
        _crop = crop;
        Width = width;
        Height = height;
        _regionX = regionX;
        _regionY = regionY;
        GpuName = gpuName;
        Pixels = new byte[width * height * 4];
        _clean = new byte[width * height * 4];
        _stride = width * 4;
    }

    private readonly IDXGIFactory1 _factory;
    private readonly IDXGIAdapter1 _adapter;
    private readonly IDXGIOutput _output;
    private readonly IDXGIOutput1 _output1;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private IDXGIOutputDuplication _duplication;
    private readonly ID3D11Texture2D _staging;
    private readonly Box _crop;
    private readonly int _regionX;
    private readonly int _regionY;
    private readonly int _stride;
    private readonly byte[] _clean;
    private bool _hasFrame;
    private bool _acquired;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }
    public string GpuName { get; }

    public static DxgiDesktopCapture Open(RecordingRegion region)
    {
        var target = DxgiDisplays.Find(region)
            ?? throw new InvalidOperationException("Не найден монитор для этой области");

        var cropX = Math.Max(0, region.X - target.Left);
        var cropY = Math.Max(0, region.Y - target.Top);
        var width = Math.Min(region.Width, target.Right - target.Left - cropX);
        var height = Math.Min(region.Height, target.Bottom - target.Top - cropY);
        width -= width % 2;
        height -= height % 2;
        if (width < 16 || height < 16)
            throw new InvalidOperationException("Область слишком маленькая для записи");

        var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        ThrowIfFailed(factory.EnumAdapters1((uint)target.Adapter, out var adapter), "EnumAdapters");
        ThrowIfFailed(adapter.EnumOutputs((uint)target.Index, out var output), "EnumOutputs");
        var output1 = Qi<IDXGIOutput1>(output);

        var levels = new[]
        {
            FeatureLevel.Level_11_1,
            FeatureLevel.Level_11_0,
            FeatureLevel.Level_10_1,
            FeatureLevel.Level_10_0
        };
        var hr = CreateD3D11Device(
            adapter.NativePointer,
            0,
            IntPtr.Zero,
            (uint)DeviceCreationFlags.BgraSupport,
            levels,
            (uint)levels.Length,
            7,
            out var devicePtr,
            out _,
            out var contextPtr);
        if (hr < 0 || devicePtr == IntPtr.Zero || contextPtr == IntPtr.Zero)
            throw new InvalidOperationException($"D3D11CreateDevice 0x{hr:X8}");
        var device = new ID3D11Device(devicePtr);
        var context = new ID3D11DeviceContext(contextPtr);

        IDXGIOutputDuplication duplication;
        try
        {
            duplication = output1.DuplicateOutput(device);
        }
        catch (SharpGenException ex)
        {
            device.Dispose();
            context.Dispose();
            output1.Dispose();
            output.Dispose();
            adapter.Dispose();
            factory.Dispose();
            throw new InvalidOperationException(
                "Не удалось открыть захват этого монитора. Закрой другие рекордеры и попробуй снова.\n" + ex.Message,
                ex);
        }

        var staging = device.CreateTexture2D(new Texture2DDescription(
            Format.B8G8R8A8_UNorm,
            (uint)width,
            (uint)height,
            1,
            1,
            BindFlags.None,
            ResourceUsage.Staging,
            CpuAccessFlags.Read,
            1,
            0,
            ResourceOptionFlags.None));

        var crop = new Box(cropX, cropY, 0, cropX + width, cropY + height, 1);
        var gpu = adapter.Description.Description?.Trim() ?? target.Name;
        SessionLog.Write(
            $"capture {gpu} output {target.Left},{target.Top}-{target.Right},{target.Bottom} crop {cropX},{cropY} {width}x{height}");

        return new DxgiDesktopCapture(
            factory, adapter, output, output1, device, context,
            duplication, staging, crop, width, height, region.X, region.Y, gpu);
    }

    public bool TryUpdate(int timeoutMs)
    {
        try
        {
            if (_acquired)
            {
                _duplication.ReleaseFrame();
                _acquired = false;
            }

            var result = _duplication.AcquireNextFrame((uint)Math.Max(0, timeoutMs), out var info, out var resource);
            if (result == Vortice.DXGI.ResultCode.WaitTimeout)
                return false;
            if (result == Vortice.DXGI.ResultCode.AccessLost)
            {
                RecreateDuplication();
                return false;
            }
            if (result.Failure)
                return false;

            _acquired = true;
            if (info.LastPresentTime == 0 && info.AccumulatedFrames == 0)
            {
                resource.Dispose();
                _duplication.ReleaseFrame();
                _acquired = false;
                return false;
            }

            var texture = Qi<ID3D11Texture2D>(resource);
            try
            {
                _context.CopySubresourceRegion(_staging, 0, 0, 0, 0, texture, 0, _crop);
            }
            finally
            {
                texture.Dispose();
                resource.Dispose();
                _duplication.ReleaseFrame();
                _acquired = false;
            }

            MappedSubresource mapped;
            _context.Map(_staging, 0, MapMode.Read, MapFlags.None, out mapped);
            try
            {
                for (var y = 0; y < Height; y++)
                {
                    Marshal.Copy(
                        IntPtr.Add(mapped.DataPointer, y * (int)mapped.RowPitch),
                        _clean,
                        y * _stride,
                        _stride);
                }
            }
            finally
            {
                _context.Unmap(_staging, 0);
            }

            _hasFrame = true;
            return true;
        }
        catch (SharpGenException)
        {
            RecreateDuplication();
            return false;
        }
    }

    public bool EnsureFirstFrame(int timeoutMs = 1500)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (TryUpdate(80) && _hasFrame)
                return true;
        }
        return _hasFrame;
    }

    public void ComposeFrame(bool includeCursor)
    {
        Buffer.BlockCopy(_clean, 0, Pixels, 0, _clean.Length);
        if (includeCursor)
            DrawCursor();
    }

    private void DrawCursor()
    {
        var cursor = new NativeMethods.CursorInfo { Size = Marshal.SizeOf<NativeMethods.CursorInfo>() };
        if (!NativeMethods.GetCursorInfo(ref cursor) || (cursor.Flags & NativeMethods.CursorShowing) == 0)
            return;

        if (!NativeMethods.GetIconInfo(cursor.Cursor, out var icon))
            return;
        try
        {
            var x = cursor.Screen.X - _regionX - icon.HotspotX;
            var y = cursor.Screen.Y - _regionY - icon.HotspotY;
            if (x >= Width || y >= Height || x + 64 < 0 || y + 64 < 0)
                return;

            var handle = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
            try
            {
                using var bmp = new Bitmap(Width, Height, _stride, PixelFormat.Format32bppArgb, handle.AddrOfPinnedObject());
                using var g = Graphics.FromImage(bmp);
                var hdc = g.GetHdc();
                try
                {
                    NativeMethods.DrawIconEx(hdc, x, y, cursor.Cursor, 0, 0, 0, IntPtr.Zero, NativeMethods.DiNormal);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }
            finally
            {
                handle.Free();
            }
        }
        finally
        {
            if (icon.Mask != IntPtr.Zero) NativeMethods.DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) NativeMethods.DeleteObject(icon.Color);
        }
    }

    private void RecreateDuplication()
    {
        try
        {
            if (_acquired)
            {
                try { _duplication.ReleaseFrame(); } catch { /* ignore */ }
                _acquired = false;
            }
            _duplication.Dispose();
            _duplication = _output1.DuplicateOutput(_device);
        }
        catch (Exception ex)
        {
            SessionLog.Write("DDA recreate: " + ex.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_acquired)
                _duplication.ReleaseFrame();
        }
        catch { /* ignore */ }

        _duplication.Dispose();
        _staging.Dispose();
        _context.Dispose();
        _device.Dispose();
        _output1.Dispose();
        _output.Dispose();
        _adapter.Dispose();
        _factory.Dispose();
    }

    [DllImport("d3d11.dll", EntryPoint = "D3D11CreateDevice")]
    private static extern int CreateD3D11Device(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        FeatureLevel[] featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out IntPtr device,
        out FeatureLevel featureLevel,
        out IntPtr context);

    private static T Qi<T>(CppObject obj) where T : ComObject
    {
        var guid = typeof(T).GUID;
        var hr = Marshal.QueryInterface(obj.NativePointer, ref guid, out var ptr);
        if (hr != 0 || ptr == IntPtr.Zero)
            throw new InvalidOperationException($"QueryInterface {typeof(T).Name} 0x{hr:X8}");
        return (T)Activator.CreateInstance(typeof(T), ptr)!;
    }

    private static void ThrowIfFailed(Result result, string what)
    {
        if (result.Failure)
            throw new InvalidOperationException($"{what}: {result}");
    }
}
