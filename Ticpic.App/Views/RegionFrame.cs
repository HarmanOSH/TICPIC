using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ticpic.App.Models;
using Ticpic.App.Native;
using Ticpic.App.Services;

namespace Ticpic.App.Views;

public sealed class RegionFrame : IDisposable
{
    private const int Visual = 2;
    private const int HitOut = 18;
    private const int HitIn = 10;
    private const int Corner = 36;
    private const int MinSize = 64;

    private readonly Strip _top = new(StripSide.Top);
    private readonly Strip _bottom = new(StripSide.Bottom);
    private readonly Strip _left = new(StripSide.Left);
    private readonly Strip _right = new(StripSide.Right);
    private readonly MovePill _pill = new();
    private readonly Strip[] _strips;
    private RecordingRegion _region;
    private bool _interactive = true;
    private SolidColorBrush _fill = new(Color.FromRgb(110, 168, 255));
    private DragKind _drag;
    private NativeMethods.Point _dragStart;
    private RecordingRegion _regionStart;

    public RegionFrame()
    {
        _strips = [_top, _bottom, _left, _right];
        foreach (var strip in _strips)
        {
            strip.MouseLeftButtonDown += OnStripDown;
            strip.MouseMove += OnStripMove;
            strip.MouseLeftButtonUp += OnDragUp;
        }

        _pill.MouseLeftButtonDown += (_, e) => Begin(DragKind.Move, e, _pill);
        _pill.MouseMove += OnStripMove;
        _pill.MouseLeftButtonUp += OnDragUp;
        _pill.Cursor = Cursors.SizeAll;
    }

    public RecordingRegion Region => _region;
    public event Action<RecordingRegion>? Changed;

    public void Show(RecordingRegion region)
    {
        _region = region;
        ApplyColor();
        foreach (var strip in _strips)
            strip.Show();
        _pill.Show();
        Layout();
    }

    public void SetAccent(Color color)
    {
        _fill = new SolidColorBrush(color);
        ApplyColor();
    }

    public void SetInteractive(bool enabled)
    {
        _interactive = enabled;
        foreach (var strip in _strips)
            strip.IsHitTestVisible = enabled;
        _pill.IsHitTestVisible = enabled;
    }

    public void Close()
    {
        foreach (var strip in _strips)
        {
            try { strip.Close(); } catch { /* ignore */ }
        }
        try { _pill.Close(); } catch { /* ignore */ }
    }

    public void Dispose() => Close();

    private void ApplyColor()
    {
        foreach (var strip in _strips)
            strip.Accent = _fill;
        _pill.Accent = _fill;
    }

    private void Layout()
    {
        var r = _region;
        NativeMethods.PlacePhysical(_top, r.X - HitOut, r.Y - HitOut, r.Width + HitOut * 2, HitOut + HitIn);
        NativeMethods.PlacePhysical(_bottom, r.X - HitOut, r.Y + r.Height - HitIn, r.Width + HitOut * 2, HitOut + HitIn);
        NativeMethods.PlacePhysical(_left, r.X - HitOut, r.Y - HitOut, HitOut + HitIn, r.Height + HitOut * 2);
        NativeMethods.PlacePhysical(_right, r.X + r.Width - HitIn, r.Y - HitOut, HitOut + HitIn, r.Height + HitOut * 2);

        var scale = NativeMethods.DipScale(_top);
        foreach (var strip in _strips)
            strip.FitVisual(scale);

        var pillScale = NativeMethods.DipScale(_pill);
        var pillW = (int)Math.Ceiling(148 * pillScale);
        var pillH = (int)Math.Ceiling(28 * pillScale);
        var px = r.X + (r.Width - pillW) / 2;
        var py = r.Y - HitOut - pillH - 4;
        NativeMethods.PlacePhysical(_pill, px, py, pillW, pillH);
        _pill.SetSize(r.SizeText);
    }

    private void OnStripDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Strip)
            return;
        NativeMethods.GetCursorPos(out var pt);
        var kind = KindAt(pt);
        if (kind == DragKind.None)
            return;
        Begin(kind, e, (Window)sender);
    }

    private void OnStripMove(object sender, MouseEventArgs e)
    {
        if (_drag != DragKind.None && e.LeftButton == MouseButtonState.Pressed)
        {
            NativeMethods.GetCursorPos(out var pt);
            var dx = pt.X - _dragStart.X;
            var dy = pt.Y - _dragStart.Y;
            _region = ApplyDrag(_regionStart, _drag, dx, dy);
            Layout();
            Changed?.Invoke(_region);
            return;
        }

        if (sender is not Window window)
            return;
        NativeMethods.GetCursorPos(out var hover);
        var kind = KindAt(hover);
        window.Cursor = kind == DragKind.None ? Cursors.Arrow : CursorFor(kind);
    }

    private DragKind KindAt(NativeMethods.Point pt)
    {
        var r = _region;
        if (pt.X < r.X - HitOut || pt.X > r.X + r.Width + HitOut
            || pt.Y < r.Y - HitOut || pt.Y > r.Y + r.Height + HitOut)
            return DragKind.None;

        var inNw = pt.X <= r.X + Corner && pt.Y <= r.Y + Corner
            && !(pt.X > r.X + HitIn && pt.Y > r.Y + HitIn);
        if (inNw) return DragKind.NW;

        var inNe = pt.X >= r.X + r.Width - Corner && pt.Y <= r.Y + Corner
            && !(pt.X < r.X + r.Width - HitIn && pt.Y > r.Y + HitIn);
        if (inNe) return DragKind.NE;

        var inSw = pt.X <= r.X + Corner && pt.Y >= r.Y + r.Height - Corner
            && !(pt.X > r.X + HitIn && pt.Y < r.Y + r.Height - HitIn);
        if (inSw) return DragKind.SW;

        var inSe = pt.X >= r.X + r.Width - Corner && pt.Y >= r.Y + r.Height - Corner
            && !(pt.X < r.X + r.Width - HitIn && pt.Y < r.Y + r.Height - HitIn);
        if (inSe) return DragKind.SE;

        if (pt.Y >= r.Y - HitOut && pt.Y <= r.Y + HitIn)
            return DragKind.N;
        if (pt.Y >= r.Y + r.Height - HitIn && pt.Y <= r.Y + r.Height + HitOut)
            return DragKind.S;
        if (pt.X >= r.X - HitOut && pt.X <= r.X + HitIn)
            return DragKind.W;
        if (pt.X >= r.X + r.Width - HitIn && pt.X <= r.X + r.Width + HitOut)
            return DragKind.E;
        return DragKind.None;
    }

    private static Cursor CursorFor(DragKind kind) => kind switch
    {
        DragKind.N or DragKind.S => Cursors.SizeNS,
        DragKind.E or DragKind.W => Cursors.SizeWE,
        DragKind.NW or DragKind.SE => Cursors.SizeNWSE,
        DragKind.NE or DragKind.SW => Cursors.SizeNESW,
        _ => Cursors.SizeAll
    };

    private void Begin(DragKind kind, MouseButtonEventArgs e, Window window)
    {
        if (!_interactive)
            return;
        _drag = kind;
        window.Cursor = CursorFor(kind);
        NativeMethods.GetCursorPos(out _dragStart);
        _regionStart = _region;
        window.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Window window && window.IsMouseCaptured)
            window.ReleaseMouseCapture();
        _drag = DragKind.None;
        e.Handled = true;
    }

    private static RecordingRegion ApplyDrag(RecordingRegion start, DragKind kind, int dx, int dy)
    {
        var x = start.X;
        var y = start.Y;
        var w = start.Width;
        var h = start.Height;
        if (kind == DragKind.Move)
        {
            x += dx;
            y += dy;
        }
        else
        {
            if (kind is DragKind.W or DragKind.NW or DragKind.SW)
            {
                x += dx;
                w -= dx;
            }
            if (kind is DragKind.E or DragKind.NE or DragKind.SE)
                w += dx;
            if (kind is DragKind.N or DragKind.NW or DragKind.NE)
            {
                y += dy;
                h -= dy;
            }
            if (kind is DragKind.S or DragKind.SW or DragKind.SE)
                h += dy;
        }

        if (w < MinSize)
        {
            if (kind is DragKind.W or DragKind.NW or DragKind.SW)
                x = start.X + start.Width - MinSize;
            w = MinSize;
        }
        if (h < MinSize)
        {
            if (kind is DragKind.N or DragKind.NW or DragKind.NE)
                y = start.Y + start.Height - MinSize;
            h = MinSize;
        }

        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        x = Math.Clamp(x, vs.Left, vs.Right - MinSize);
        y = Math.Clamp(y, vs.Top, vs.Bottom - MinSize);
        w = Math.Min(w, vs.Right - x);
        h = Math.Min(h, vs.Bottom - y);
        return RecordingRegion.FromPhysical(x, y, x + w, y + h);
    }

    private enum DragKind { None, Move, N, S, E, W, NE, NW, SE, SW }

    private enum StripSide { Top, Bottom, Left, Right }

    private sealed class Strip : Window
    {
        public Strip(StripSide side)
        {
            _side = side;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            Background = Brushes.Transparent;
            _line = new Border { Background = Brushes.DeepSkyBlue };
            Content = new Grid { Children = { _line } };
            Loaded += (_, _) => NativeMethods.StyleOverlay(this);
        }

        private readonly StripSide _side;
        private readonly Border _line;

        public Brush Accent
        {
            set => _line.Background = value;
        }

        public void FitVisual(double scale)
        {
            var pad = HitOut / scale;
            var inset = HitIn / scale;
            switch (_side)
            {
                case StripSide.Top:
                    _line.Width = double.NaN;
                    _line.Height = Visual;
                    _line.HorizontalAlignment = HorizontalAlignment.Stretch;
                    _line.VerticalAlignment = VerticalAlignment.Top;
                    _line.Margin = new Thickness(pad, pad, pad, 0);
                    break;
                case StripSide.Bottom:
                    _line.Width = double.NaN;
                    _line.Height = Visual;
                    _line.HorizontalAlignment = HorizontalAlignment.Stretch;
                    _line.VerticalAlignment = VerticalAlignment.Top;
                    _line.Margin = new Thickness(pad, inset, pad, 0);
                    break;
                case StripSide.Left:
                    _line.Width = Visual;
                    _line.Height = double.NaN;
                    _line.HorizontalAlignment = HorizontalAlignment.Left;
                    _line.VerticalAlignment = VerticalAlignment.Stretch;
                    _line.Margin = new Thickness(pad, pad, 0, pad);
                    break;
                default:
                    _line.Width = Visual;
                    _line.Height = double.NaN;
                    _line.HorizontalAlignment = HorizontalAlignment.Left;
                    _line.VerticalAlignment = VerticalAlignment.Stretch;
                    _line.Margin = new Thickness(inset, pad, 0, pad);
                    break;
            }
        }
    }

    private sealed class MovePill : Window
    {
        private readonly TextBlock _label;
        private readonly Border _chrome;

        public MovePill()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            Background = new SolidColorBrush(Color.FromRgb(17, 17, 17));
            _label = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(242, 242, 240)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0)
            };
            _chrome = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(17, 17, 17)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(110, 168, 255)),
                BorderThickness = new Thickness(1),
                Child = _label
            };
            Content = _chrome;
            Loaded += (_, _) => NativeMethods.StyleOverlay(this);
        }

        public Brush Accent
        {
            set => _chrome.BorderBrush = value;
        }

        public void SetSize(string text) => _label.Text = text;
    }
}
