using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ticpic.App.Services;

public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\TICPIC.SingleInstance";
    private const string EventName = @"Local\TICPIC.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private readonly RegisteredWaitHandle _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle activate, RegisteredWaitHandle wait)
    {
        _mutex = mutex;
        _activate = activate;
        _wait = wait;
    }

    public static SingleInstance? Acquire(Action onActivate)
    {
        var mutex = new Mutex(false, MutexName);
        try
        {
            if (!mutex.WaitOne(0))
            {
                mutex.Dispose();
                SignalExisting();
                return null;
            }
        }
        catch (AbandonedMutexException)
        {
            // Previous process crashed while holding the mutex. We own it now.
        }

        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        var wait = ThreadPool.RegisterWaitForSingleObject(
            activate,
            (_, _) =>
            {
                try { onActivate(); } catch { /* window may already be closing */ }
            },
            null,
            Timeout.Infinite,
            false);
        return new SingleInstance(mutex, activate, wait);
    }

    public void Dispose()
    {
        _wait.Unregister(null);
        _activate.Dispose();
        _mutex.Dispose();
    }

    private static void SignalExisting()
    {
        var current = Environment.ProcessId;
        foreach (var process in Process.GetProcessesByName("TICPIC"))
        {
            if (process.Id == current)
                continue;
            AllowSetForegroundWindow(process.Id);
        }

        try
        {
            using var ev = EventWaitHandle.OpenExisting(EventName);
            ev.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The first process is still starting.
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
}
