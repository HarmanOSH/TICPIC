using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;

namespace Ticpic.App.Services;

public sealed class FfmpegLocator
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    public const string DownloadUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";

    public string? ExePath { get; private set; }
    public bool IsReady => !string.IsNullOrWhiteSpace(ExePath) && File.Exists(ExePath);

    public event Action<string>? StatusChanged;
    public event Action<double>? ProgressChanged;

    public string BundledDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TICPIC", "ffmpeg");

    public bool TryLocate()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe"),
            Path.Combine(BundledDir, "ffmpeg.exe"),
            FindOnPath("ffmpeg.exe")
        };

        ExePath = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        return IsReady;
    }

    public async Task EnsureAsync(CancellationToken ct = default)
    {
        if (TryLocate())
        {
            ProgressChanged?.Invoke(1);
            return;
        }

        Directory.CreateDirectory(BundledDir);
        StatusChanged?.Invoke("Скачиваю FFmpeg…");

        var zipPath = Path.Combine(BundledDir, "ffmpeg.zip");
        await DownloadAsync(zipPath, ct);

        StatusChanged?.Invoke("Распаковываю FFmpeg…");
        var extractDir = Path.Combine(BundledDir, "extract");
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, true);
        ZipFile.ExtractToDirectory(zipPath, extractDir);

        var ffmpeg = Directory.EnumerateFiles(extractDir, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new FileNotFoundException("В архиве нет ffmpeg.exe");
        var target = Path.Combine(BundledDir, "ffmpeg.exe");
        File.Copy(ffmpeg, target, true);

        var ffprobe = Directory.EnumerateFiles(extractDir, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (ffprobe != null)
            File.Copy(ffprobe, Path.Combine(BundledDir, "ffprobe.exe"), true);

        try
        {
            File.Delete(zipPath);
            Directory.Delete(extractDir, true);
        }
        catch
        {
            // cache cleanup is best-effort
        }

        ExePath = target;
        ProgressChanged?.Invoke(1);
    }

    private async Task DownloadAsync(string zipPath, CancellationToken ct)
    {
        using var response = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(zipPath);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0)
                ProgressChanged?.Invoke(readTotal / (double)total);
        }
    }

    public static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        return path.Split(Path.PathSeparator)
            .Select(dir => Path.Combine(dir.Trim(), fileName))
            .FirstOrDefault(File.Exists);
    }

    public async Task<string> RunAsync(string arguments, int timeoutMs = 15000, CancellationToken ct = default)
    {
        if (!IsReady)
            throw new InvalidOperationException("FFmpeg не найден");

        var psi = new ProcessStartInfo
        {
            FileName = ExePath!,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.Environment["AV_LOG_FORCE_NOCOLOR"] = "1";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить FFmpeg");
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        using var timeout = new CancellationTokenSource(timeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await proc.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { proc.Kill(true); } catch { /* ignore */ }
        }

        var stderr = await errTask;
        var stdout = await outTask;
        return stdout + Environment.NewLine + stderr;
    }
}
