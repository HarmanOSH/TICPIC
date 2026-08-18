using System.IO;
using System.Text;

namespace Ticpic.App.Services;

public static class SessionLog
{
    public static void Write(string message)
    {
        try
        {
            var path = Path.Combine(SettingsStore.LogDir, "session.log");
            Directory.CreateDirectory(SettingsStore.LogDir);
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch
        {
            // logging must never break recording
        }
    }
}
