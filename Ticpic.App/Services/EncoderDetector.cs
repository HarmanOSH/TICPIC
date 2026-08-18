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

        if (Nvenc)
        {
            var probe = await _ffmpeg.RunAsync(
                "-hide_banner -f lavfi -i color=c=black:s=128x72:d=0.2 -c:v h264_nvenc -f null -",
                8000);
            if (probe.Contains("does not support", StringComparison.OrdinalIgnoreCase) ||
                probe.Contains("Error while opening encoder", StringComparison.OrdinalIgnoreCase) ||
                probe.Contains("Function not implemented", StringComparison.OrdinalIgnoreCase))
            {
                SessionLog.Write("NVENC в списке есть, драйвер старый — беру CPU");
                Nvenc = false;
            }
        }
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
}
