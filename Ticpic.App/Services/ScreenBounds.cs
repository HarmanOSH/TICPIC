using System.Windows.Forms;
using Ticpic.App.Models;

namespace Ticpic.App.Services;

public static class ScreenBounds
{
    public static RecordingRegion Primary()
    {
        var b = Screen.PrimaryScreen?.Bounds ?? Screen.FromPoint(System.Drawing.Point.Empty).Bounds;
        return Even(b.X, b.Y, b.Width, b.Height);
    }

    public static RecordingRegion FromCursor()
    {
        var b = Screen.FromPoint(Cursor.Position).Bounds;
        return Even(b.X, b.Y, b.Width, b.Height);
    }

    public static RecordingRegion Virtual()
    {
        var b = SystemInformation.VirtualScreen;
        return Even(b.X, b.Y, b.Width, b.Height);
    }

    public static Screen ScreenFor(RecordingRegion region)
    {
        var pt = new System.Drawing.Point(region.X + region.Width / 2, region.Y + region.Height / 2);
        return Screen.FromPoint(pt);
    }

    public static (int Adapter, int OutputIndex, uint VendorId, int OffsetX, int OffsetY, int Width, int Height)? ToDdagrab(RecordingRegion region)
    {
        var output = DxgiDisplays.Find(region);
        if (output == null)
            return null;

        var x = Math.Max(0, region.X - output.Value.Left);
        var y = Math.Max(0, region.Y - output.Value.Top);
        var w = Math.Min(region.Width, output.Value.Right - output.Value.Left - x);
        var h = Math.Min(region.Height, output.Value.Bottom - output.Value.Top - y);
        w -= w % 2;
        h -= h % 2;
        if (w < 16) w = 16;
        if (h < 16) h = 16;
        return (output.Value.Adapter, output.Value.Index, output.Value.VendorId, x, y, w, h);
    }

    public static bool IsOnScreen(RecordingRegion region)
    {
        var vs = SystemInformation.VirtualScreen;
        return region.Width >= 64 && region.Height >= 64
            && region.X < vs.Right && region.Y < vs.Bottom
            && region.X + region.Width > vs.Left
            && region.Y + region.Height > vs.Top;
    }

    private static RecordingRegion Even(int x, int y, int w, int h)
    {
        w -= w % 2;
        h -= h % 2;
        return new RecordingRegion(x, y, w, h);
    }
}
