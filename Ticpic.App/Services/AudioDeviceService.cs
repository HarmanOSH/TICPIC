using System.Text.RegularExpressions;
using Ticpic.App.Models;

namespace Ticpic.App.Services;

public sealed class AudioDeviceService
{
    private static readonly Regex ModernDevice = new(
        @"\""(?<name>.+?)\""\s*\((?<kind>audio|video|none)\)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LegacyHeader = new(
        @"DirectShow audio devices",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LegacyName = new(
        @"\""(?<name>[^\""]+)\""",
        RegexOptions.Compiled);

    private static readonly Regex AltLine = new(
        @"Alternative name\s+\""(?<alt>[^\""]+)\""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public AudioDeviceService(FfmpegLocator ffmpeg)
    {
        _ffmpeg = ffmpeg;
    }

    private readonly FfmpegLocator _ffmpeg;
    private IReadOnlyList<AudioDeviceInfo> _devices = [];

    public IReadOnlyList<AudioDeviceInfo> Devices => _devices;

    public async Task RefreshAsync()
    {
        if (!_ffmpeg.IsReady)
        {
            _devices = CoreAudioCapture.List();
            return;
        }

        var output = await _ffmpeg.RunAsync("-hide_banner -list_devices true -f dshow -i dummy", 12000);
        SessionLog.Write("dshow devices:\n" + TrimForLog(output));
        var parsed = Parse(output);
        if (parsed.Count == 0)
        {
            SessionLog.Write("FFmpeg не отдал аудио, беру список из Windows");
            parsed = CoreAudioCapture.List();
        }

        _devices = parsed;
        SessionLog.Write("микрофоны: " + string.Join(" | ", _devices.Select(d => d.DisplayName)));
    }

    public static IReadOnlyList<AudioDeviceInfo> Parse(string ffmpegOutput)
    {
        var modern = ParseModern(ffmpegOutput);
        if (modern.Count > 0)
            return Dedup(modern);

        return Dedup(ParseLegacy(ffmpegOutput));
    }

    private static List<AudioDeviceInfo> ParseModern(string ffmpegOutput)
    {
        var devices = new List<AudioDeviceInfo>();
        string? pendingName = null;
        var pendingIsAudio = false;
        foreach (var raw in SplitLines(ffmpegOutput))
        {
            var alt = AltLine.Match(raw);
            if (alt.Success && pendingName != null)
            {
                if (pendingIsAudio)
                {
                    devices.Add(new AudioDeviceInfo
                    {
                        DisplayName = pendingName,
                        FfmpegInput = alt.Groups["alt"].Value
                    });
                }

                pendingName = null;
                pendingIsAudio = false;
                continue;
            }

            var modern = ModernDevice.Match(raw.Trim());
            if (!modern.Success)
                continue;

            Flush(devices, pendingName, pendingIsAudio);
            pendingName = modern.Groups["name"].Value;
            pendingIsAudio = modern.Groups["kind"].Value.Equals("audio", StringComparison.OrdinalIgnoreCase);
        }

        Flush(devices, pendingName, pendingIsAudio);
        return devices;
    }

    private static List<AudioDeviceInfo> ParseLegacy(string ffmpegOutput)
    {
        var devices = new List<AudioDeviceInfo>();
        var audioSection = false;
        string? pendingName = null;

        foreach (var raw in SplitLines(ffmpegOutput))
        {
            var line = raw.Trim();
            if (LegacyHeader.IsMatch(line))
            {
                audioSection = true;
                continue;
            }

            if (audioSection && line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase))
                break;

            if (!audioSection)
                continue;

            var alt = AltLine.Match(raw);
            if (alt.Success && pendingName != null)
            {
                devices.Add(new AudioDeviceInfo
                {
                    DisplayName = pendingName,
                    FfmpegInput = alt.Groups["alt"].Value
                });
                pendingName = null;
                continue;
            }

            var name = LegacyName.Match(line);
            if (!name.Success || line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase))
                continue;

            Flush(devices, pendingName, true);
            pendingName = name.Groups["name"].Value;
        }

        Flush(devices, pendingName, true);
        return devices;
    }

    private static void Flush(List<AudioDeviceInfo> devices, string? name, bool isAudio)
    {
        if (name == null || !isAudio)
            return;
        devices.Add(new AudioDeviceInfo { DisplayName = name, FfmpegInput = name });
    }

    private static IReadOnlyList<AudioDeviceInfo> Dedup(IEnumerable<AudioDeviceInfo> devices) =>
        devices
            .GroupBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

    private static IEnumerable<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n');

    private static string TrimForLog(string text)
    {
        var lines = SplitLines(text).Where(l => l.Contains('"') || l.Contains("device", StringComparison.OrdinalIgnoreCase));
        return string.Join('\n', lines.Take(40));
    }
}
