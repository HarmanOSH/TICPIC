namespace Ticpic.App.Models;

public sealed class AppSettings
{
    public string? MicrophoneId { get; set; }
    public QualityPreset Quality { get; set; } = QualityPreset.Balanced;
    public EncoderKind Encoder { get; set; } = EncoderKind.Auto;
    public bool IncludeCursor { get; set; } = true;
    public bool CopyFileOnSave { get; set; } = true;
    public bool RecordSystemAudio { get; set; }
    public int CountdownSeconds { get; set; }
    public string? LastFolder { get; set; }
    public List<string> RecentFolders { get; set; } = [];
    public string FilenamePattern { get; set; } = "TICPIC {yyyy-MM-dd HH-mm-ss}";
    public int LastRegionX { get; set; }
    public int LastRegionY { get; set; }
    public int LastRegionW { get; set; }
    public int LastRegionH { get; set; }
    public string HotkeyPlay { get; set; } = "Ctrl+Alt+G";
    public string HotkeyPause { get; set; } = "Ctrl+Alt+P";
    public string HotkeyStop { get; set; } = "Ctrl+Alt+S";

    public RecordingRegion? LastRegion =>
        LastRegionW >= 64 && LastRegionH >= 64
            ? new RecordingRegion(LastRegionX, LastRegionY, LastRegionW, LastRegionH)
            : null;

    public void RememberFolder(string folder)
    {
        LastFolder = folder;
        RecentFolders.RemoveAll(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > 8)
            RecentFolders.RemoveRange(8, RecentFolders.Count - 8);
    }

    public void RememberRegion(RecordingRegion region)
    {
        LastRegionX = region.X;
        LastRegionY = region.Y;
        LastRegionW = region.Width;
        LastRegionH = region.Height;
    }
}
