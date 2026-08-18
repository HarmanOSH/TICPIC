namespace Ticpic.App.Models;

public readonly record struct RecordingRegion(int X, int Y, int Width, int Height)
{
    public static RecordingRegion FromPhysical(int x1, int y1, int x2, int y2)
    {
        var left = Math.Min(x1, x2);
        var top = Math.Min(y1, y2);
        var width = Math.Abs(x2 - x1);
        var height = Math.Abs(y2 - y1);
        width -= width % 2;
        height -= height % 2;
        if (width < 16) width = 16;
        if (height < 16) height = 16;
        return new RecordingRegion(left, top, width, height);
    }

    public string SizeText => $"{Width}×{Height}";
}
