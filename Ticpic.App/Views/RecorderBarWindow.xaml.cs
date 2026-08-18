using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ticpic.App.Models;
using Ticpic.App.Native;
using Ticpic.App.Services;

namespace Ticpic.App.Views;

public partial class RecorderBarWindow : Window
{
    public RecorderBarWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        Loaded += OnLoaded;
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) =>
        {
            if (_host.Recorder.State == RecorderState.Recording)
            {
                _elapsed++;
                TimerText.Text = TimeSpan.FromSeconds(_elapsed).ToString(@"mm\:ss");
            }
        };
        _host.Recorder.StateChanged += OnStateChanged;
        Closed += (_, _) => _host.Recorder.StateChanged -= OnStateChanged;
    }

    private readonly AppHost _host;
    private readonly DispatcherTimer _timer = new();
    private int _elapsed;
    private RecordingRegion _region;

    public void Arm(RecordingRegion region)
    {
        _region = region;
        _elapsed = 0;
        TimerText.Text = "00:00";
        ApplyState(RecorderState.Idle);
        Show();
    }

    public void Reposition(RecordingRegion region)
    {
        _region = region;
        if (IsLoaded)
            PlaceOnRight();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NativeMethods.ExcludeFromCapture(this);
        PlaceOnRight();
        var anim = new DoubleAnimation(90, 0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, anim);
    }

    private void PlaceOnRight()
    {
        var screen = ScreenBounds.ScreenFor(_region);
        var scale = NativeMethods.DipScale(this);
        var width = (int)Math.Ceiling(Width * scale);
        var height = (int)Math.Ceiling(Height * scale);
        var x = screen.Bounds.Right - width - (int)(16 * scale);
        var y = screen.Bounds.Y + (screen.Bounds.Height - height) / 2;
        var bar = new System.Drawing.Rectangle(x, y, width, height);
        var rec = new System.Drawing.Rectangle(_region.X, _region.Y, _region.Width, _region.Height);
        if (bar.IntersectsWith(rec))
            x = screen.Bounds.X + (int)(16 * scale);
        NativeMethods.PlacePhysical(this, x, y, width, height);
    }

    private void OnStateChanged(RecorderState state)
    {
        Dispatcher.Invoke(() => ApplyState(state));
    }

    private void ApplyState(RecorderState state)
    {
        PauseBtn.IsEnabled = state == RecorderState.Recording;
        StartBtn.IsEnabled = state != RecorderState.Recording;
        RecDot.Fill = (Brush)FindResource("RecordBrush");
        RecDot.Opacity = state == RecorderState.Recording ? 1 : 0.85;
        TimerText.Foreground = (Brush)FindResource(state switch
        {
            RecorderState.Recording => "RecordBrush",
            RecorderState.Paused => "PauseBrush",
            _ => "MutedBrush"
        });

        if (state == RecorderState.Recording)
            _timer.Start();
        else
            _timer.Stop();
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _host.StartOrResumeAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "TICPIC", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        await _host.PauseAsync();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        await _host.StopAsync();
    }
}
