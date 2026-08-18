using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ticpic.App.Native;
using Ticpic.App.Services;
using FormsScreen = System.Windows.Forms.Screen;

namespace Ticpic.App.Views;

public partial class RegionPickerWindow : Window
{
    public RegionPickerWindow(FormsScreen screen, RegionPickSession session)
    {
        _screen = screen;
        _session = session;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
        _session.Changed += OnSessionChanged;
    }

    private readonly FormsScreen _screen;
    private readonly RegionPickSession _session;
    private double _scale = 1;
    private int _lastBadgeX = int.MinValue;
    private int _lastBadgeY = int.MinValue;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NativeMethods.PlacePhysical(this, _screen.Bounds.X, _screen.Bounds.Y, _screen.Bounds.Width, _screen.Bounds.Height);
        _scale = NativeMethods.DipScale(this);
        ShadeFull.Width = ActualWidth;
        ShadeFull.Height = ActualHeight;
        Topmost = true;
        Activate();
        Focus();
        Canvas.SetLeft(Hint, Math.Max(16, (ActualWidth - 260) / 2));
        Canvas.SetTop(Hint, 28);
        CompositionTarget.Rendering += OnRender;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= OnRender;
        _session.Changed -= OnSessionChanged;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            _session.Cancel();
        base.OnKeyDown(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        NativeMethods.GetCursorPos(out var pt);
        _session.Begin(pt);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        NativeMethods.GetCursorPos(out var pt);
        _session.Move(pt);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        _session.End();
        e.Handled = true;
    }

    private void OnSessionChanged()
    {
        if (Dispatcher.CheckAccess())
            Redraw();
        else
            Dispatcher.BeginInvoke(Redraw, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void OnRender(object? sender, EventArgs e)
    {
        if (_session.Dragging)
        {
            CursorBadge.Visibility = Visibility.Collapsed;
            return;
        }

        NativeMethods.GetCursorPos(out var pt);
        if (!_screen.Bounds.Contains(pt.X, pt.Y))
        {
            CursorBadge.Visibility = Visibility.Collapsed;
            return;
        }

        if (pt.X == _lastBadgeX && pt.Y == _lastBadgeY)
            return;
        _lastBadgeX = pt.X;
        _lastBadgeY = pt.Y;

        var x = (pt.X - _screen.Bounds.X) / _scale;
        var y = (pt.Y - _screen.Bounds.Y) / _scale;
        CursorBadge.Visibility = Visibility.Visible;
        BadgeMove.X = x + 18;
        BadgeMove.Y = y + 18;
        CursorLabel.Text = $"{pt.X}, {pt.Y}";
    }

    private void Redraw()
    {
        if (!_session.Dragging)
        {
            ShadeFull.Visibility = Visibility.Visible;
            ShadeTop.Visibility = Visibility.Collapsed;
            ShadeBottom.Visibility = Visibility.Collapsed;
            ShadeLeft.Visibility = Visibility.Collapsed;
            ShadeRight.Visibility = Visibility.Collapsed;
            SelRect.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var bounds = _screen.Bounds;
        var sel = _session.Preview;
        var left = (sel.X - bounds.X) / _scale;
        var top = (sel.Y - bounds.Y) / _scale;
        var right = (sel.X + sel.Width - bounds.X) / _scale;
        var bottom = (sel.Y + sel.Height - bounds.Y) / _scale;
        var width = ActualWidth;
        var height = ActualHeight;

        ShadeFull.Visibility = Visibility.Collapsed;
        Place(ShadeTop, 0, 0, width, Math.Max(0, top));
        Place(ShadeBottom, 0, Math.Max(0, bottom), width, Math.Max(0, height - Math.Max(0, bottom)));
        Place(ShadeLeft, 0, Math.Max(0, top), Math.Max(0, left), Math.Max(0, Math.Min(height, bottom) - Math.Max(0, top)));
        Place(ShadeRight, Math.Max(0, right), Math.Max(0, top), Math.Max(0, width - Math.Max(0, right)), Math.Max(0, Math.Min(height, bottom) - Math.Max(0, top)));

        if (right > 0 && bottom > 0 && left < width && top < height)
        {
            Place(SelRect, left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
            SizeBadge.Visibility = Visibility.Visible;
            SizeLabel.Text = sel.SizeText;
            SizeMove.X = Math.Clamp(left, 12, Math.Max(12, width - 120));
            SizeMove.Y = Math.Max(12, top - 36);
        }
        else
        {
            SelRect.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
        }
    }

    private static void Place(System.Windows.Shapes.Rectangle rect, double x, double y, double w, double h)
    {
        rect.Visibility = w > 0 && h > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rect.Visibility != Visibility.Visible)
            return;
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        rect.Width = w;
        rect.Height = h;
    }
}
