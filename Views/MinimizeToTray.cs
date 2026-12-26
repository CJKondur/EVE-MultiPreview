using System;
using System.Windows;

namespace EveMultiPreview.Views;

/// <summary>App › General › Minimize to tray: a minimized window is hidden, so it leaves the taskbar, and
/// <see cref="Restore"/> brings it back as it was before (maximized or not).</summary>
public sealed class MinimizeToTray
{
    private readonly Window _window;
    private WindowState _last;

    /// <param name="on">Asked at every minimize.</param>
    /// <param name="hidden">Told once the window went to the tray.</param>
    public MinimizeToTray(Window window, Func<bool> on, Action hidden)
    {
        _window = window;
        _last = window.WindowState == WindowState.Minimized ? WindowState.Normal : window.WindowState;
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState != WindowState.Minimized) { _last = window.WindowState; return; }
            if (!on()) return;
            InTray = true;
            window.Hide();
            hidden();
        };
    }

    public bool InTray { get; private set; }

    public void Restore()
    {
        if (InTray)
        {
            InTray = false;
            _window.Show();   // first: WPF only restores a window that is shown
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = _last;
    }
}
