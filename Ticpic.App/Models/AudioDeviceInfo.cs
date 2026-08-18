namespace Ticpic.App.Models;

public sealed class AudioDeviceInfo
{
    public required string DisplayName { get; init; }
    public required string FfmpegInput { get; init; }

    public override string ToString() => DisplayName;
}
