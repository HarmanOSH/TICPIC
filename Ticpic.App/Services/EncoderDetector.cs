using System.Diagnostics;
using System.IO;
using System.Text;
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

        Nvenc = Nvenc && await ProbeAsync(EncoderKind.Nvenc);
        Amf = Amf && await ProbeAsync(EncoderKind.Amf);
        Qsv = Qsv && await ProbeAsync(EncoderKind.Qsv);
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

    public void Disable(EncoderKind encoder)
    {
        switch (encoder)
        {
            case EncoderKind.Nvenc:
                Nvenc = false;
                break;
            case EncoderKind.Amf:
                Amf = false;
                break;
            case EncoderKind.Qsv:
                Qsv = false;
                break;
        }

        SessionLog.Write($"encoder {encoder} отключён, дальше {Best}");
    }

    private async Task<bool> ProbeAsync(EncoderKind encoder)
    {
        var q = QualityProfiles.Get(QualityPreset.Balanced);
        const int width = 640;
        const int height = 360;
        const int frames = 15;
        var tmp = Path.Combine(Path.GetTempPath(), $"ticpic-probe-{encoder}-{Guid.NewGuid():N}.mp4");
        var args =
            $"-hide_banner -y -f rawvideo -pix_fmt bgra -video_size {width}x{height} -framerate 30 -i pipe:0 " +
            $"-vf format=yuv420p {EncoderCommand.Video(encoder, q)} -an -movflags +frag_keyframe+empty_moov \"{tmp}\"";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpeg.ExePath!,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.Environment["AV_LOG_FORCE_NOCOLOR"] = "1";

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить FFmpeg");
            var errTask = proc.StandardError.ReadToEndAsync();
            await Task.Delay(250);
            var frame = OpaqueFrame(width, height);
            try
            {
                var stream = proc.StandardInput.BaseStream;
                for (var i = 0; i < frames && !proc.HasExited; i++)
                    stream.Write(frame, 0, frame.Length);
                stream.Flush();
                proc.StandardInput.Close();
            }
            catch
            {
                try { proc.Kill(true); } catch { /* ignore */ }
            }

            if (!await WaitAsync(proc, 8000))
            {
                try { proc.Kill(true); } catch { /* ignore */ }
                SessionLog.Write($"{encoder} недоступен (таймаут)");
                return false;
            }

            var err = await errTask;
            var size = File.Exists(tmp) ? new FileInfo(tmp).Length : 0;
            if (LooksBroken(err) || proc.ExitCode != 0 || size < 512)
            {
                SessionLog.Write($"{encoder} недоступен ({size} байт, code={proc.ExitCode})");
                if (!string.IsNullOrWhiteSpace(err))
                    SessionLog.Write(TrimProbe(err));
                return false;
            }

            SessionLog.Write($"{encoder} ок ({size} байт)");
            return true;
        }
        catch (Exception ex)
        {
            SessionLog.Write($"{encoder} недоступен: {ex.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    private static byte[] OpaqueFrame(int width, int height)
    {
        var frame = new byte[width * height * 4];
        for (var i = 0; i < frame.Length; i += 4)
        {
            frame[i] = 16;
            frame[i + 1] = 16;
            frame[i + 2] = 16;
            frame[i + 3] = 255;
        }

        return frame;
    }

    private static async Task<bool> WaitAsync(Process proc, int ms)
    {
        try
        {
            using var cts = new CancellationTokenSource(ms);
            await proc.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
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
        || err.Contains("Device creation failed", StringComparison.OrdinalIgnoreCase)
        || err.Contains("CreateComponent failed", StringComparison.OrdinalIgnoreCase)
        || err.Contains("No capable devices found", StringComparison.OrdinalIgnoreCase)
        || err.Contains("not supported by the device", StringComparison.OrdinalIgnoreCase)
        || err.Contains("Error while opening encoder", StringComparison.OrdinalIgnoreCase);

    private static string TrimProbe(string err)
    {
        var lines = err.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .TakeLast(8);
        return string.Join('\n', lines);
    }
}
