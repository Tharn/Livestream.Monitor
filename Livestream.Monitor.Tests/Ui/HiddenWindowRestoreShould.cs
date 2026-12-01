using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.Core.UI;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class HiddenWindowRestoreShould
{
    [Fact]
    public Task ShowAHiddenWindowWhichWindowsRestores() => StaThread.Run(() =>
    {
        const int Restore = 9;
        var window = new Window { Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false };
        HiddenWindowRestore.Attach(window);
        window.Show();
        window.WindowState = WindowState.Minimized;
        window.Hide();
        ProcessQueuedWork();
        Assert.False(window.IsVisible);

        ShowWindow(new WindowInteropHelper(window).Handle, Restore);

        // Windows has restored the window, but WPF still considers it hidden.
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.False(window.IsVisible);
        ProcessQueuedWork();
        Assert.True(window.IsVisible);

        window.Close();
        return Task.CompletedTask;
    });

    private static void ProcessQueuedWork()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);
}
