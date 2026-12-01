using System;
using System.Windows;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>
/// Shows a hidden window again when something other than the app restores it. Windows can restore a window which is
/// minimized to the tray, for example with Win+Up. WPF still considers that window hidden and draws nothing in it.
/// </summary>
internal static class HiddenWindowRestore
{
    public static void Attach(Window window) => window.StateChanged += (_, _) =>
    {
        // Wait until Windows has finished changing the window before showing it.
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (window.WindowState != WindowState.Minimized && !window.IsVisible) window.Show();
        }));
    };
}
