using System.IO;
using System.Windows;

namespace Ticpic.App.Services;

public static class ClipboardShare
{
    public static void CopyFile(string path)
    {
        var files = new System.Collections.Specialized.StringCollection { path };
        Clipboard.SetFileDropList(files);
    }

    public static void CopyPath(string path) => Clipboard.SetText(path);

    public static void OpenInExplorer(string path)
    {
        if (Directory.Exists(path))
        {
            System.Diagnostics.Process.Start("explorer.exe", path);
            return;
        }

        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
    }
}
