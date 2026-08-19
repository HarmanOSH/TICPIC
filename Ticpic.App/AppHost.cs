using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Ticpic.App.Models;
using Ticpic.App.Native;
using Ticpic.App.Services;
using Ticpic.App.Views;
using Forms = System.Windows.Forms;

namespace Ticpic.App;

public sealed class AppHost : IDisposable
{
    public AppHost()
    {
        Settings.Load();
        Ffmpeg = new FfmpegLocator();
        Encoders = new EncoderDetector(Ffmpeg);
        Audio = new AudioDeviceService(Ffmpeg);
        Recorder = new RecorderService(Ffmpeg, Encoders);
        Recorder.Log += SessionLog.Write;
        Recorder.StateChanged += OnRecorderState;
        Ffmpeg.StatusChanged += text => StatusChanged?.Invoke(text);
        Ffmpeg.ProgressChanged += value => ProgressChanged?.Invoke(value);
    }

    public SettingsStore Settings { get; } = new();
    public FfmpegLocator Ffmpeg { get; }
    public EncoderDetector Encoders { get; }
    public AudioDeviceService Audio { get; }
    public RecorderService Recorder { get; }

    public MainWindow? Main { get; set; }
    public event Action<string>? StatusChanged;
    public event Action<double>? ProgressChanged;

    private RegionFrame? _frame;
    private RecorderBarWindow? _bar;
    private RecordingRegion _region;
    private AudioDeviceInfo? _mic;
    private Forms.NotifyIcon? _tray;
    private System.Drawing.Icon? _trayIcon;
    private bool _exit;
    private bool _picking;
    private bool _stopping;
    private HwndSource? _hwndSource;

    private static readonly Color IdleColor = Color.FromRgb(110, 168, 255);
    private static readonly Color RecColor = Color.FromRgb(255, 77, 106);
    private static readonly Color PauseColor = Color.FromRgb(230, 180, 34);

    public async Task BootAsync()
    {
        try
        {
            await Ffmpeg.EnsureAsync();
            await Encoders.DetectAsync();
            await Audio.RefreshAsync();
            StatusChanged?.Invoke("");
        }
        catch (Exception ex)
        {
            SessionLog.Write(ex.ToString());
            StatusChanged?.Invoke("Не удалось подготовить FFmpeg: " + ex.Message);
        }
    }

    public void AttachMain(MainWindow window)
    {
        Main = window;
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
            ApplyHotkeys();
        };
        window.Closing += (_, e) =>
        {
            if (_exit) return;
            e.Cancel = true;
            window.Hide();
        };
        CreateTray();
    }

    public async Task ArmRegionAsync()
    {
        if (_picking || Recorder.State != RecorderState.Idle)
            return;
        _picking = true;
        Main?.Hide();
        try
        {
            var region = await RegionPicker.PickAsync();
            if (region == null)
            {
                Main?.Show();
                return;
            }
            Arm(region.Value);
        }
        finally
        {
            _picking = false;
        }
    }

    public void ArmThisScreen()
    {
        Main?.Hide();
        Arm(ScreenBounds.FromCursor());
    }

    public void ArmLastRegion()
    {
        var last = Settings.Current.LastRegion;
        if (last == null || !ScreenBounds.IsOnScreen(last.Value))
        {
            _ = ArmRegionAsync();
            return;
        }

        Main?.Hide();
        Arm(last.Value);
    }

    public void Arm(RecordingRegion region)
    {
        _region = region;
        _mic = Main?.SelectedMicrophone;
        Settings.Current.RememberRegion(region);
        Settings.Save();
        Main?.RefreshLastRegion();
        DismissStage();
        _frame = new RegionFrame();
        _frame.Changed += OnRegionMoved;
        _frame.SetAccent(IdleColor);
        _frame.Show(region);
        _bar = new RecorderBarWindow(this);
        _bar.Arm(region);
        _bar.Closed += (_, _) =>
        {
            if (Recorder.State == RecorderState.Idle)
                _frame?.Close();
        };
    }

    public async Task StartOrResumeAsync()
    {
        if (!Ffmpeg.IsReady)
            throw new InvalidOperationException("FFmpeg ещё не готов");

        if (Recorder.State == RecorderState.Paused)
        {
            await Recorder.ResumeAsync();
            return;
        }

        if (Recorder.State == RecorderState.Recording)
            return;

        if (_frame != null)
            _region = _frame.Region;
        Settings.Current.RememberRegion(_region);
        Settings.Save();
        _frame?.SetInteractive(false);
        _frame?.SetAccent(RecColor);

        await Recorder.StartAsync(new RecordingRequest
        {
            Region = _region,
            Microphone = _mic,
            Quality = QualityProfiles.Normalize(Settings.Current.Quality),
            Encoder = Settings.Current.Encoder,
            IncludeCursor = Settings.Current.IncludeCursor
        });
    }

    public async Task PlayAsync()
    {
        if (Recorder.State == RecorderState.Recording)
            return;

        if (Recorder.State == RecorderState.Idle && _bar == null)
        {
            var last = Settings.Current.LastRegion;
            if (last == null || !ScreenBounds.IsOnScreen(last.Value))
                return;
            Main?.Hide();
            Arm(last.Value);
        }

        try
        {
            await StartOrResumeAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "TICPIC", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public Task PauseAsync() => Recorder.PauseAsync();

    public async Task StopAsync()
    {
        if (_stopping)
            return;
        _stopping = true;
        try
        {
            if (Recorder.State == RecorderState.Idle && _bar != null)
            {
                CancelArmed();
                return;
            }

            if (Recorder.State == RecorderState.Idle)
                return;

            string path;
            try
            {
                path = await Recorder.StopAsync();
            }
            catch (EmptyRecordingException)
            {
                Settings.Current.Encoder = EncoderKind.Software;
                Settings.Save();
                MessageBox.Show(
                    "Видеокарта не записала кадры. Переключил кодирование на процессор — нажми Старт ещё раз.",
                    "TICPIC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                CancelArmed();
                return;
            }
            catch (Exception ex)
            {
                SessionLog.Write(ex.ToString());
                MessageBox.Show(ex.Message, "TICPIC", MessageBoxButton.OK, MessageBoxImage.Warning);
                CancelArmed();
                return;
            }

            DismissStage();
            var save = new SaveWindow(this, path);
            save.Closed += (_, _) =>
            {
                Main?.RefreshLastRegion();
                Main?.Show();
            };
            save.Show();
            save.Activate();
        }
        finally
        {
            _stopping = false;
        }
    }

    public void CancelArmed()
    {
        Recorder.Cancel();
        DismissStage();
        Main?.Show();
    }

    public void SuspendHotkeys()
    {
        if (_hwndSource == null)
            return;
        for (var i = 1; i <= 3; i++)
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, i);
    }

    public void ApplyHotkeys()
    {
        if (_hwndSource == null)
            return;
        SuspendHotkeys();
        TryRegister(1, Settings.Current.HotkeyPlay, "Ctrl+Alt+G");
        TryRegister(2, Settings.Current.HotkeyPause, "Ctrl+Alt+P");
        TryRegister(3, Settings.Current.HotkeyStop, "Ctrl+Alt+S");
    }

    private void TryRegister(int id, string stored, string fallback)
    {
            var chord = HotkeyChord.Parse(stored, HotkeyChord.Parse(fallback, new HotkeyChord { Ctrl = true, Alt = true, KeyName = "R" }));
        if (!chord.TryGetVirtualKey(out var vk) || _hwndSource == null)
            return;
        if (!NativeMethods.RegisterHotKey(_hwndSource.Handle, id, chord.Modifiers, vk))
            SessionLog.Write("не удалось повесить " + chord);
    }

    private void OnRegionMoved(RecordingRegion region)
    {
        _region = region;
        Settings.Current.RememberRegion(region);
        Settings.Save();
        _bar?.Reposition(region);
        Main?.RefreshLastRegion();
    }

    private void OnRecorderState(RecorderState state)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            switch (state)
            {
                case RecorderState.Recording:
                    _frame?.SetAccent(RecColor);
                    _frame?.SetInteractive(false);
                    break;
                case RecorderState.Paused:
                    _frame?.SetAccent(PauseColor);
                    _frame?.SetInteractive(false);
                    break;
                case RecorderState.Idle:
                    _frame?.SetAccent(IdleColor);
                    _frame?.SetInteractive(true);
                    break;
            }
        });
    }

    private void DismissStage()
    {
        try { _bar?.Close(); } catch { /* ignore */ }
        try { _frame?.Close(); } catch { /* ignore */ }
        _bar = null;
        _frame = null;
    }

    private void CreateTray()
    {
        _trayIcon = CreateTrayIcon();
        _tray = new Forms.NotifyIcon
        {
            Visible = true,
            Text = "TICPIC",
            Icon = _trayIcon
        };
        _tray.DoubleClick += (_, _) =>
        {
            Main?.Show();
            Main?.Activate();
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Запись области", null, async (_, _) => await ArmRegionAsync());
        menu.Items.Add("Прошлая область", null, (_, _) => ArmLastRegion());
        menu.Items.Add("Этот экран", null, (_, _) => ArmThisScreen());
        menu.Items.Add("Открыть TICPIC", null, (_, _) => { Main?.Show(); Main?.Activate(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Exit());
        _tray.ContextMenuStrip = menu;
    }

    private static System.Drawing.Icon CreateTrayIcon()
    {
        var exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
        {
            var extracted = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            if (extracted != null)
                return (System.Drawing.Icon)extracted.Clone();
        }

        var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
        var resource = Application.GetResourceStream(uri);
        if (resource != null)
            return new System.Drawing.Icon(resource.Stream);

        return System.Drawing.SystemIcons.Application;
    }

    public void Exit()
    {
        _exit = true;
        if (_tray != null) _tray.Visible = false;
        _tray?.Dispose();
        _trayIcon?.Dispose();
        Recorder.Dispose();
        Application.Current.Shutdown();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WM_HOTKEY)
            return IntPtr.Zero;

        handled = true;
        switch (wParam.ToInt32())
        {
            case 1:
                _ = PlayAsync();
                break;
            case 2:
                _ = PauseAsync();
                break;
            case 3:
                _ = StopAsync();
                break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        SuspendHotkeys();
        _hwndSource?.RemoveHook(WndProc);
        if (_tray != null) _tray.Visible = false;
        _tray?.Dispose();
        _trayIcon?.Dispose();
        Recorder.Dispose();
        _frame?.Dispose();
    }
}
