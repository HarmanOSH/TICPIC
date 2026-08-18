using System.Windows.Forms;
using Ticpic.App.Models;
using Ticpic.App.Native;

namespace Ticpic.App.Services;

public sealed class RegionPickSession
{
    public bool Dragging { get; private set; }
    public NativeMethods.Point Start;
    public NativeMethods.Point Current;

    public event Action? Changed;
    public event Action<RecordingRegion>? Completed;
    public event Action? Cancelled;

    public RecordingRegion Preview => RecordingRegion.FromPhysical(Start.X, Start.Y, Current.X, Current.Y);

    public void Begin(NativeMethods.Point point)
    {
        Dragging = true;
        Start = point;
        Current = point;
        Changed?.Invoke();
    }

    public void Move(NativeMethods.Point point)
    {
        Current = point;
        if (Dragging)
            Changed?.Invoke();
    }

    public void End()
    {
        if (!Dragging)
            return;
        Dragging = false;
        NativeMethods.GetCursorPos(out Current);
        var region = Preview;
        if (Math.Abs(Current.X - Start.X) < 8 || Math.Abs(Current.Y - Start.Y) < 8)
        {
            Changed?.Invoke();
            return;
        }

        Completed?.Invoke(region);
    }

    public void Cancel() => Cancelled?.Invoke();
}

public static class RegionPicker
{
    public static Task<RecordingRegion?> PickAsync()
    {
        var tcs = new TaskCompletionSource<RecordingRegion?>();
        var session = new RegionPickSession();
        var overlays = new List<Views.RegionPickerWindow>();

        void Finish(RecordingRegion? region)
        {
            foreach (var overlay in overlays.ToArray())
            {
                try { overlay.Close(); } catch { /* ignore */ }
            }
            overlays.Clear();
            tcs.TrySetResult(region);
        }

        session.Completed += region => Finish(region);
        session.Cancelled += () => Finish(null);

        foreach (Screen screen in Screen.AllScreens)
        {
            var overlay = new Views.RegionPickerWindow(screen, session);
            overlays.Add(overlay);
            overlay.Show();
        }

        return tcs.Task;
    }
}
