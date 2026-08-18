using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Ticpic.App.Services;

namespace Ticpic.App.Views;

public partial class SaveWindow : Window
{
    public SaveWindow(AppHost host, string tempPath)
    {
        _host = host;
        _tempPath = tempPath;
        InitializeComponent();
        var pattern = host.Settings.Current.FilenamePattern;
        var name = pattern
            .Replace("{yyyy-MM-dd HH-mm-ss}", DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"), StringComparison.Ordinal);
        NameBox.Text = name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? name : name + ".mp4";
    }

    private readonly AppHost _host;
    private readonly string _tempPath;
    private string? _savedPath;

    private async void LastFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = _host.Settings.Current.LastFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            NewFolder_Click(sender, e);
            return;
        }
        await SaveToAsync(folder);
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Папка для записи",
            InitialDirectory = _host.Settings.Current.LastFolder
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };
        if (dialog.ShowDialog(this) == true)
            await SaveToAsync(dialog.FolderName);
    }

    private async Task SaveToAsync(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var dest = Path.Combine(folder, Sanitize(NameBox.Text));
            if (File.Exists(dest))
                dest = Unique(dest);
            await Task.Run(() => File.Copy(_tempPath, dest, false));
            _savedPath = dest;
            _host.Settings.Current.RememberFolder(folder);
            _host.Settings.Save();
            StatusText.Visibility = Visibility.Visible;
            StatusText.Text = "Готово";
            ClipboardShare.OpenInExplorer(dest);

            if (_host.Settings.Current.CopyFileOnSave)
            {
                ClipboardShare.CopyFile(dest);
                StatusText.Visibility = Visibility.Visible;
                StatusText.Text = "Сохранено и скопировано — Ctrl+V в чат";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "TICPIC", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var path = _savedPath ?? _tempPath;
        ClipboardShare.CopyFile(path);
        StatusText.Visibility = Visibility.Visible;
        StatusText.Text = "Файл в буфере — вставь в Telegram / Discord";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        ClipboardShare.OpenInExplorer(_savedPath ?? _tempPath);
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_savedPath == null)
        {
            _host.Recorder.CleanupSession();
            Close();
            return;
        }

        try { File.Delete(_savedPath); } catch { /* ignore */ }
        _savedPath = null;
        StatusText.Visibility = Visibility.Visible;
        StatusText.Text = "Файл удалён";
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _host.Recorder.CleanupSession();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_savedPath == null)
            _host.Recorder.CleanupSession();
        else
            _host.Recorder.CleanupSession();
        base.OnClosed(e);
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            name += ".mp4";
        return name;
    }

    private static string Unique(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; i < 100; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} {i}{ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
        return Path.Combine(dir, $"{stem} {Guid.NewGuid():N}{ext}");
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.LeftButton != MouseButtonState.Pressed)
            return;
        var node = e.OriginalSource as DependencyObject;
        while (node != null)
        {
            if (node is ButtonBase or TextBox)
                return;
            node = VisualTreeHelper.GetParent(node);
        }
        DragMove();
    }
}
