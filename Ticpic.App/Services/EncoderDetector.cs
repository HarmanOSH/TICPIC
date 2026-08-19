using Ticpic.App.Models;

namespace Ticpic.App.Services;

public sealed class EncoderDetector
{
    public EncoderDetector(FfmpegLocator ffmpeg)
    {
        _ffmpeg = ffmpeg;
    }

    private readonly FfmpegLocator _ffmpeg;

    public bool Nvenc { get; private set; }
    public bool Amf { get; private set; }
    public bool Qsv { get; private set; }

    public EncoderKind Best =>
        Nvenc ? EncoderKind.Nvenc :
        Amf ? EncoderKind.Amf :
        Qsv ? EncoderKind.Qsv :
        EncoderKind.Software;

    public bool CanUseDdagrab(RecordingRegion region) => DxgiDisplays.Find(region) != null;

    public async Task DetectAsync()
    {
        if (!_ffmpeg.IsReady)
            return;

        var output = await _ffmpeg.RunAsync("-hide_banner -encoders", 8000);
        Nvenc = output.Contains("h264_nvenc", StringComparison.Ordinal);
        Amf = output.Contains("h264_amf", StringComparison.Ordinal);
        Qsv = output.Contains("h264_qsv", StringComparison.Ordinal);

        var outputs = DxgiDisplays.List();
        SessionLog.Write("DXGI outputs: " + string.Join(" | ", outputs.Select(o => $"ad{o.Adapter}/out{o.Index} {o.Name} {o.Left},{o.Top}-{o.Right},{o.Bottom}")));

        Nvenc = Nvenc && await ProbeAsync("h264_nvenc", "-c:v h264_nvenc -preset p1 -tune ll");
        Amf = Amf && await ProbeAsync("h264_amf", "-c:v h264_amf -usage transcoding -quality speed");
        Qsv = Qsv && await ProbeAsync("h264_qsv", "-c:v h264_qsv -preset veryfast");
        SessionLog.Write($"encoders nvenc={Nvenc} amf={Amf} qsv={Qsv} best={Best}");
    }

    public EncoderKind Resolve(EncoderKind requested)
    {
        if (requested == EncoderKind.Auto)
            return Best;
        if (requested == EncoderKind.Nvenc && !Nvenc) return Best;
        if (requested == EncoderKind.Amf && !Amf) return Best;
        if (requested == EncoderKind.Qsv && !Qsv) return Best;
        return requested;
    }

    private async Task<bool> ProbeAsync(string name, string videoArgs)
    {
        var probe = await _ffmpeg.RunAsync(
            $"-hide_banner -f lavfi -i color=c=black:s=128x72:d=0.3 {videoArgs} -f null -",
            10000);
        if (LooksBroken(probe))
        {
            SessionLog.Write($"{name} недоступен");
            return false;
        }

        SessionLog.Write($"{name} ок");
        return true;
    }

    internal static bool LooksBroken(string err) =>
        err.Contains("opening encoder", StringComparison.OrdinalIgnoreCase)
        || err.Contains("does not support", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Function not implemented", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Failed initializing", StringComparison.OrdinalIgnoreCase)
        || err.Contains("No device available", StringComparison.OrdinalIgnoreCase)
        || err.Contains("not available on the device", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Cannot load nvcuda", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Cannot load amfrt", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Error initializing a MFX session", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Failed to create a Direct3D", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Device creation failed", StringComparison.OrdinalIgnoreCase);
}
