using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Ticpic.App.Models;

namespace Ticpic.App;

public partial class MainWindow : Window
{
    public MainWindow(AppHost host)
    {
        _host = host;
        _suppressSave = true;
        InitializeComponent();
        _host.StatusChanged += text => Dispatcher.Invoke(() =>
        {
            StatusText.Text = text;
            StatusText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        });
        _host.ProgressChanged += value => Dispatcher.Invoke(() =>
        {
            if (value is > 0 and < 1)
            {
                StatusText.Visibility = Visibility.Visible;
                StatusText.Text = $"Скачиваю FFmpeg… {value:P0}";
            }
        });
        LoadFromSettings();
        _suppressSave = false;
        RegionBtn.IsEnabled = false;
        ScreenBtn.IsEnabled = false;
        LastRegionBtn.IsEnabled = false;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private readonly AppHost _host;
    private bool _ready;
    private bool _suppressSave;
    private string? _capturingHotkey;

    public AudioDeviceInfo? SelectedMicrophone
    {
        get
        {
            if (MicBox.SelectedItem is AudioDeviceInfo device && device.FfmpegInput != "")
                return device;
            return null;
        }
    }

    public void OnEngineReady()
    {
        _suppressSave = true;
        _ready = _host.Ffmpeg.IsReady;
        RegionBtn.IsEnabled = _ready;
        ScreenBtn.IsEnabled = _ready;
        LastRegionBtn.IsEnabled = _ready;
        ReloadMics();
        ApplyQuality(_host.Settings.Current.Quality);
        RefreshLastRegion();
        _suppressSave = false;
        if (!_ready)
        {
            StatusText.Visibility = Visibility.Visible;
            StatusText.Text = "FFmpeg не готов. Проверь интернет и перезапусти TICPIC.";
        }
        else
        {
            StatusText.Text = "";
            StatusText.Visibility = Visibility.Collapsed;
        }
    }

    public void RefreshLastRegion()
    {
        var region = _host.Settings.Current.LastRegion;
        if (region is { } r && Services.ScreenBounds.IsOnScreen(r))
        {
            LastRegionBtn.Visibility = Visibility.Visible;
            LastRegionBtn.Content = $"Прошлая область  {r.SizeText}";
        }
        else
        {
            LastRegionBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void LoadFromSettings()
    {
        var s = _host.Settings.Current;
        CursorCheck.IsChecked = s.IncludeCursor;
        CopyCheck.IsChecked = s.CopyFileOnSave;
        FolderPathText.Text = s.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        ApplyQuality(s.Quality);
        RefreshHotkeyLabels();
        RefreshLastRegion();
    }

    private void RefreshHotkeyLabels()
    {
        var s = _host.Settings.Current;
        HotPlayBtn.Content = s.HotkeyPlay;
        HotPauseBtn.Content = s.HotkeyPause;
        HotStopBtn.Content = s.HotkeyStop;
    }

    private void ReloadMics()
    {
        var none = new AudioDeviceInfo { DisplayName = "Без звука", FfmpegInput = "" };
        var items = new List<AudioDeviceInfo> { none };
        items.AddRange(_host.Audio.Devices);
        MicBox.ItemsSource = items;

        var saved = _host.Settings.Current.MicrophoneId;
        var match = items.FirstOrDefault(d => !string.IsNullOrEmpty(saved) && d.FfmpegInput == saved)
            ?? items.FirstOrDefault(d => d.FfmpegInput != "")
            ?? items[0];
        MicBox.SelectedItem = match;
    }

    private void ApplyQuality(QualityPreset preset)
    {
        preset = QualityProfiles.Normalize(preset);
        QFast.IsChecked = preset == QualityPreset.Fast;
        QBalanced.IsChecked = preset == QualityPreset.Balanced;
        QUltra.IsChecked = preset == QualityPreset.Ultra;
    }

    private async void Region_Click(object sender, RoutedEventArgs e) => await _host.ArmRegionAsync();
    private void Screen_Click(object sender, RoutedEventArgs e) => _host.ArmThisScreen();
    private void LastRegion_Click(object sender, RoutedEventArgs e) => _host.ArmLastRegion();

    private void Quality_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressSave)
            return;
        _host.Settings.Current.Quality =
            QUltra.IsChecked == true ? QualityPreset.Ultra :
            QFast.IsChecked == true ? QualityPreset.Fast :
            QualityPreset.Balanced;
        _host.Settings.Save();
    }

    private void Mic_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSave)
            return;
        if (SelectedMicrophone == null && MicBox.SelectedItem is AudioDeviceInfo empty)
            _host.Settings.Current.MicrophoneId = empty.FfmpegInput;
        else
            _host.Settings.Current.MicrophoneId = SelectedMicrophone?.FfmpegInput;
        _host.Settings.Save();
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSave)
            return;
        _host.Settings.Current.IncludeCursor = CursorCheck.IsChecked == true;
        _host.Settings.Current.CopyFileOnSave = CopyCheck.IsChecked == true;
        _host.Settings.Save();
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Папка сохранения",
            InitialDirectory = _host.Settings.Current.LastFolder
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _host.Settings.Current.RememberFolder(dialog.FolderName);
        _host.Settings.Save();
        FolderPathText.Text = dialog.FolderName;
    }

    private void Hotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;
        _capturingHotkey = id;
        button.Content = "Нажми клавиши…";
        _host.SuspendHotkeys();
        button.Focus();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturingHotkey == null)
            return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Escape)
        {
            if (key == Key.Escape)
                FinishHotkeyCapture(null);
            e.Handled = true;
            return;
        }

        var chord = HotkeyChord.FromKey(Keyboard.Modifiers, key);
        e.Handled = true;
        FinishHotkeyCapture(chord);
    }

    private void FinishHotkeyCapture(HotkeyChord? chord)
    {
        var id = _capturingHotkey;
        _capturingHotkey = null;
        if (id == null)
            return;

        if (chord is { IsValid: true })
        {
            var text = chord.ToString();
            switch (id)
            {
                case "play": _host.Settings.Current.HotkeyPlay = text; break;
                case "pause": _host.Settings.Current.HotkeyPause = text; break;
                case "stop": _host.Settings.Current.HotkeyStop = text; break;
            }
            _host.Settings.Save();
        }

        RefreshHotkeyLabels();
        _host.ApplyHotkeys();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        if (_capturingHotkey != null)
            FinishHotkeyCapture(null);
        base.OnDeactivated(e);
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.LeftButton != MouseButtonState.Pressed)
            return;
        if (IsInteractive(e.OriginalSource as DependencyObject))
            return;
        DragMove();
    }

    private static bool IsInteractive(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is ButtonBase or TextBox or ComboBox or CheckBox)
                return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
