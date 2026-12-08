using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Ticpic.App.Models;
using Ticpic.App.Native;

namespace Ticpic.App.Services;

public enum RecorderState
{
    Idle,
    Recording,
    Paused
}

public sealed class RecordingRequest
{
    public required RecordingRegion Region { get; init; }
    public AudioDeviceInfo? Microphone { get; init; }
    public QualityPreset Quality { get; init; }
    public EncoderKind Encoder { get; init; }
    public bool IncludeCursor { get; init; }
}

public sealed class RecorderService : IDisposable
{
    public RecorderService(FfmpegLocator ffmpeg, EncoderDetector encoders)
    {
        _ffmpeg = ffmpeg;
        _encoders = encoders;
    }

    private readonly FfmpegLocator _ffmpeg;
    private readonly EncoderDetector _encoders;
    private readonly List<string> _segments = [];
    private readonly StringBuilder _stderr = new();
    private Process? _process;
    private RecordingRequest? _request;
    private string? _sessionDir;
    private EncoderKind _activeEncoder;
    private Task? _stderrTask;
    private Task? _pumpTask;
    private CancellationTokenSource? _pumpCts;
    private DxgiDesktopCapture? _capture;
    private bool _timerBoost;
    private int _writtenFrames;
    private int _uniqueFrames;

    public RecorderState State { get; private set; } = RecorderState.Idle;
    public event Action<RecorderState>? StateChanged;
    public event Action<string>? Log;

    public async Task StartAsync(RecordingRequest request)
    {
        if (State == RecorderState.Recording)
            return;

        _request = request;
        _activeEncoder = _encoders.Resolve(request.Encoder);
        BoostTimer();
        _segments.Clear();
        _sessionDir = Path.Combine(SettingsStore.TempDir, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(_sessionDir);
        _capture = DxgiDesktopCapture.Open(request.Region);
        if (!_capture.EnsureFirstFrame())
        {
            _capture.Dispose();
            _capture = null;
            throw new InvalidOperationException("Монитор не отдал кадр. Проверь, что область на реальном экране.");
        }
        Log?.Invoke($"захват {_capture.GpuName} {_capture.Width}x{_capture.Height}");
        await StartSegmentAsync();
    }

    public async Task PauseAsync()
    {
        if (State != RecorderState.Recording)
            return;
        await StopSegmentAsync();
        SetState(RecorderState.Paused);
    }

    public async Task ResumeAsync()
    {
        if (State != RecorderState.Paused || _request == null)
            return;
        await StartSegmentAsync();
    }

    public async Task<string> StopAsync()
    {
        if (State == RecorderState.Idle)
            throw new InvalidOperationException("Запись уже остановлена.");

        if (State == RecorderState.Recording)
            await StopSegmentAsync();

        SetState(RecorderState.Idle);
        RestoreTimer();
        _capture?.Dispose();
        _capture = null;

        if (_sessionDir == null)
            throw new InvalidOperationException("Сессия записи уже закрыта.");

        if (_segments.Count == 0)
        {
            if (_writtenFrames > 15)
                throw new InvalidOperationException("Запись оборвалась при сохранении. Нажми Старт и запиши ещё раз.");

            if (_activeEncoder != EncoderKind.Software)
            {
                _encoders.Disable(_activeEncoder);
                throw new EmptyRecordingException(_activeEncoder);
            }

            throw new InvalidOperationException("Пустая запись — ничего сохранять.");
        }

        var output = Path.Combine(_sessionDir, "final.mp4");
        if (_segments.Count == 1)
        {
            await RemuxAsync(_segments[0], output);
            return output;
        }

        await ConcatAsync(output);
        return output;
    }

    public void Cancel()
    {
        try { _process?.Kill(true); } catch { /* ignore */ }
        _process = null;
        _pumpCts?.Cancel();
        RestoreTimer();
        _capture?.Dispose();
        _capture = null;
        SetState(RecorderState.Idle);
        CleanupSession();
    }

    public void CleanupSession()
    {
        _segments.Clear();
        if (_sessionDir != null && Directory.Exists(_sessionDir))
        {
            try { Directory.Delete(_sessionDir, true); } catch { /* ignore */ }
        }
        _sessionDir = null;
        _request = null;
    }

    private async Task StartSegmentAsync()
    {
        if (_request == null || !_ffmpeg.IsReady || _capture == null)
            throw new InvalidOperationException("FFmpeg не готов");

        var path = Path.Combine(_sessionDir!, $"seg_{_segments.Count:00}.mp4");
        await StartFfmpegAsync(path);
        SetState(RecorderState.Recording);
    }

    private async Task StopSegmentAsync()
    {
        var proc = _process;
        _process = null;
        var pump = _pumpTask;
        _pumpTask = null;
        try { _pumpCts?.Cancel(); } catch { /* ignore */ }

        if (pump != null)
        {
            try { await pump.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch { /* ignore */ }
        }

        if (proc == null)
            return;

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    proc.StandardInput.BaseStream.Flush();
                    proc.StandardInput.Close();
                }
                catch { /* ignore */ }
            }

            var exited = await WaitAsync(proc, 2500);
            if (!exited)
            {
                proc.Kill(true);
                await WaitAsync(proc, 2000);
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke("stop: " + ex.Message);
            try { proc.Kill(true); } catch { /* ignore */ }
        }

        await DrainStderrAsync();
        var err = _stderr.ToString();
        if (!string.IsNullOrWhiteSpace(err))
            Log?.Invoke(err);

        proc.Dispose();

        if (string.IsNullOrWhiteSpace(_sessionDir))
            return;

        var last = Path.Combine(_sessionDir, $"seg_{_segments.Count:00}.mp4");
        if (File.Exists(last) && new FileInfo(last).Length > 1024)
            _segments.Add(last);
        else
            Log?.Invoke($"сегмент пустой ({(File.Exists(last) ? new FileInfo(last).Length : 0)} байт)");
    }

    private void PumpFrames(
        Process proc,
        DxgiDesktopCapture capture,
        bool includeCursor,
        int fps,
        CancellationToken token)
    {
        var stream = proc.StandardInput.BaseStream;
        var ticksPerFrame = Stopwatch.Frequency / Math.Max(1, fps);
        var next = Stopwatch.GetTimestamp();
        var logAt = next + Stopwatch.Frequency * 2;
        var written = 0;
        var unique = 0;
        try
        {
            while (!token.IsCancellationRequested && !proc.HasExited)
            {
                var now = Stopwatch.GetTimestamp();
                if (now < next)
                {
                    while (now < next && !token.IsCancellationRequested)
                    {
                        if (capture.TryUpdate(1))
                            unique++;
                        now = Stopwatch.GetTimestamp();
                        var remainMs = (next - now) * 1000 / Stopwatch.Frequency;
                        if (remainMs > 2)
                            Thread.Sleep(1);
                    }
                }
                else if (now - next > ticksPerFrame)
                {
                    // Encoder fell behind. Skip the missed slots instead of
                    // bursting frames, which would play faster than the audio.
                    next = now;
                }

                if (token.IsCancellationRequested || proc.HasExited)
                    break;

                if (capture.TryUpdate(0))
                    unique++;
                capture.ComposeFrame(includeCursor);

                stream.Write(capture.Pixels, 0, capture.Pixels.Length);
                written++;
                _writtenFrames++;
                _uniqueFrames += unique > 0 ? 1 : 0;
                next += ticksPerFrame;

                now = Stopwatch.GetTimestamp();
                if (now >= logAt)
                {
                    Log?.Invoke($"кадры {written / 2.0:0.0}/с, уникальных {unique / 2.0:0.0}/с (цель {fps})");
                    written = 0;
                    unique = 0;
                    logAt += Stopwatch.Frequency * 2;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Log?.Invoke("pipe: " + ex.Message);
        }
    }

    private async Task RemuxAsync(string input, string output)
    {
        var args = $"-y -i \"{input}\" -c copy -movflags +faststart \"{output}\"";
        var proc = StartProcess(args);
        PumpStderr(proc);
        await WaitAsync(proc, 30000);
        await DrainStderrAsync();
        proc.Dispose();

        if (File.Exists(output) && new FileInfo(output).Length > 1024)
            return;

        File.Copy(input, output, true);
    }

    private async Task ConcatAsync(string output)
    {
        var listPath = Path.Combine(_sessionDir!, "concat.txt");
        var list = string.Join('\n', _segments.Select(p => "file '" + p.Replace('\\', '/') + "'"));
        await File.WriteAllTextAsync(listPath, list + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var args = $"-y -f concat -safe 0 -i \"{listPath}\" -c copy -movflags +faststart \"{output}\"";
        var proc = StartProcess(args);
        PumpStderr(proc);
        var ok = await WaitAsync(proc, 60000);
        await DrainStderrAsync();
        Log?.Invoke(_stderr.ToString());
        proc.Dispose();

        if (!ok || !File.Exists(output) || new FileInfo(output).Length < 1024)
        {
            args = $"-y -f concat -safe 0 -i \"{listPath}\" -c:v libx264 -preset veryfast -crf 20 -c:a aac -b:a 160k -movflags +faststart \"{output}\"";
            proc = StartProcess(args);
            PumpStderr(proc);
            await WaitAsync(proc, 120000);
            await DrainStderrAsync();
            Log?.Invoke(_stderr.ToString());
            proc.Dispose();
        }

        if (!File.Exists(output))
            throw new InvalidOperationException("Не удалось склеить сегменты записи");
    }

    private string BuildArgs(RecordingRequest request, string output, EncoderKind encoder)
    {
        var q = QualityProfiles.Get(request.Quality);
        var width = _capture!.Width;
        var height = _capture.Height;
        var sb = new StringBuilder();
        sb.Append("-y ");
        sb.Append("-use_wallclock_as_timestamps 1 ");
        sb.Append("-f rawvideo -pix_fmt bgra ");
        sb.Append(CultureInfo.InvariantCulture, $"-video_size {width}x{height} -framerate {q.Fps} ");
        sb.Append("-thread_queue_size 1024 -i pipe:0 ");

        if (request.Microphone != null)
        {
            sb.Append("-f dshow -thread_queue_size 1024 -audio_buffer_size 50 ");
            sb.Append($"-i audio=\"{Escape(request.Microphone.FfmpegInput)}\" ");
        }

        var vf = new List<string>();
        if (q.MaxWidth is int max && width > max)
            vf.Add($"scale={max}:-2");
        vf.Add("format=yuv420p");
        vf.Add("setpts=PTS-STARTPTS");
        vf.Add($"fps={q.Fps}");
        sb.Append($"-vf \"{string.Join(',', vf)}\" ");
        sb.Append(EncoderCommand.Video(encoder, q));
        sb.Append(' ');

        if (request.Microphone != null)
            sb.Append("-af aresample=async=1000:first_pts=0 -c:a aac -b:a 160k -ac 2 -shortest ");
        else
            sb.Append("-an ");

        sb.Append("-movflags +frag_keyframe+empty_moov ");
        sb.Append($"\"{output}\"");
        return sb.ToString();
    }

    private async Task StartFfmpegAsync(string path)
    {
        if (!await TryStartEncoderAsync(path, _activeEncoder) && _activeEncoder != EncoderKind.Software)
        {
            Log?.Invoke("Железо не потянуло, переключаюсь на CPU");
            _activeEncoder = EncoderKind.Software;
            await TryStartEncoderAsync(path, _activeEncoder);
        }

        if (_process == null || _process.HasExited)
        {
            await DrainStderrAsync();
            throw new InvalidOperationException("FFmpeg не запустился:\n" + TrimError(_stderr.ToString()));
        }
    }

    private async Task<bool> TryStartEncoderAsync(string path, EncoderKind encoder)
    {
        await StopPumpAsync();
        try { _process?.Kill(true); } catch { /* ignore */ }
        _process = null;
        var args = BuildArgs(_request!, path, encoder);
        Log?.Invoke("ffmpeg " + args);
        _process = StartProcess(args);
        PumpStderr(_process);
        var proc = _process;
        var capture = _capture ?? throw new InvalidOperationException("Захват экрана не готов");
        var request = _request ?? throw new InvalidOperationException("Запись не подготовлена");
        _writtenFrames = 0;
        _uniqueFrames = 0;
        _pumpCts = new CancellationTokenSource();
        var fps = QualityProfiles.Get(request.Quality).Fps;
        var token = _pumpCts.Token;
        _pumpTask = Task.Run(() => PumpFrames(proc, capture, request.IncludeCursor, fps, token));
        if (await WaitEncoderReadyAsync())
            return true;
        await StopPumpAsync();
        try { _process?.Kill(true); } catch { /* ignore */ }
        await DrainStderrAsync();
        Log?.Invoke(_stderr.ToString());
        return false;
    }

    private async Task StopPumpAsync()
    {
        try { _pumpCts?.Cancel(); } catch { /* ignore */ }
        try { if (_process is { HasExited: false }) _process.Kill(true); } catch { /* ignore */ }
        var pump = _pumpTask;
        _pumpTask = null;
        if (pump != null)
        {
            try { await pump.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { /* ignore */ }
        }
        _pumpCts?.Dispose();
        _pumpCts = null;
    }

    private async Task<bool> WaitEncoderReadyAsync()
    {
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(120);
            if (_process == null)
                return false;
            if (_process.HasExited)
                return false;
            if (EncoderDetector.LooksBroken(_stderr.ToString()))
            {
                try { _process.Kill(true); } catch { /* ignore */ }
                return false;
            }
        }

        return _process is { HasExited: false };
    }

    private void BoostTimer()
    {
        if (_timerBoost)
            return;
        NativeMethods.timeBeginPeriod(1);
        _timerBoost = true;
    }

    private void RestoreTimer()
    {
        if (!_timerBoost)
            return;
        NativeMethods.timeEndPeriod(1);
        _timerBoost = false;
    }

    private void PumpStderr(Process proc)
    {
        _stderr.Clear();
        _stderrTask = Task.Run(async () =>
        {
            try
            {
                while (await proc.StandardError.ReadLineAsync() is { } line)
                {
                    _stderr.AppendLine(line);
                    if (line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("failed", StringComparison.OrdinalIgnoreCase))
                        Log?.Invoke(line);
                }
            }
            catch
            {
                // process closed
            }
        });
    }

    private async Task DrainStderrAsync()
    {
        if (_stderrTask == null)
            return;
        try { await _stderrTask.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch { /* ignore */ }
        _stderrTask = null;
    }

    private Process StartProcess(string args)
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
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить FFmpeg");
        try { proc.PriorityClass = ProcessPriorityClass.High; } catch { /* ignore */ }
        return proc;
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

    private void SetState(RecorderState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }

    private static string Escape(string value) => value.Replace("\"", "\\\"");

    private static string TrimError(string err)
    {
        var lines = err.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .TakeLast(12);
        return string.Join('\n', lines);
    }

    public void Dispose()
    {
        try { _process?.Kill(true); } catch { /* ignore */ }
        _process?.Dispose();
        _pumpCts?.Cancel();
        _capture?.Dispose();
        RestoreTimer();
    }
}

public sealed class EmptyRecordingException : InvalidOperationException
{
    public EmptyRecordingException(EncoderKind encoder)
        : base("Видеокарта не записала кадры. Переключил кодирование на процессор — нажми Старт ещё раз.")
    {
        Encoder = encoder;
    }

    public EncoderKind Encoder { get; }
}
