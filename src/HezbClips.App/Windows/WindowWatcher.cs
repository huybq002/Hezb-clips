using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace HezbClips.App.Windows;

/// <summary>While a window is being recorded: notices when it is minimised, restored or destroyed (polls a few times a second).</summary>
sealed class WindowWatcher : IDisposable
{
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);

    readonly IntPtr _hwnd;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    bool _minimised, _gone;

    public event Action? Minimised;
    public event Action? Restored;
    public event Action? Destroyed;

    public WindowWatcher(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    void Tick()
    {
        if (_gone) return;
        if (!IsWindow(_hwnd)) { _gone = true; _timer.Stop(); Destroyed?.Invoke(); return; }
        var min = IsIconic(_hwnd);
        if (min == _minimised) return;
        _minimised = min;
        if (min) Minimised?.Invoke(); else Restored?.Invoke();
    }

    public void Dispose() => _timer.Stop();
}
