using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Livestream.Monitor.Core.UI;
using Livestream.Monitor.Tests.TestFramework;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class MainWindowPlacementShould
{
    private const int Maximize = 3;
    private const int Minimize = 6;
    private static readonly WindowLocation Saved = new(X: 100, Y: 120, Width: 640, Height: 400);

    [Fact]
    public Task RestoreAndSaveTheSizeAndPosition() => WithWindow(Saved, (handle, path) =>
    {
        var placement = Place(handle, path);

        Assert.False(placement.RestoreMaximized);
        Assert.True(GetWindowRect(handle, out var restored));
        Assert.Equal(
            (Saved.X, Saved.Y, Saved.X + Saved.Width, Saved.Y + Saved.Height),
            (restored.Left, restored.Top, restored.Right, restored.Bottom));

        const uint NoZOrderOrActivate = 0x0004 | 0x0010;
        Assert.True(SetWindowPos(handle, IntPtr.Zero, 80, 90, 700, 450, NoZOrderOrActivate));
        placement.Capture();
        placement.Save();

        Assert.True(WindowLocationFile.TryLoad(path, out var saved));
        Assert.Equal(new WindowLocation(X: 80, Y: 90, Width: 700, Height: 450), saved);
    });

    [Fact]
    public Task KeepTheNormalBoundsOfAWindowClosedWhileMaximizedAndMinimized() => WithWindow(Saved, (handle, path) =>
    {
        var placement = Place(handle, path);

        ShowWindow(handle, Maximize);
        placement.Capture();
        ShowWindow(handle, Minimize);
        placement.Capture();
        placement.Save();

        Assert.True(WindowLocationFile.TryLoad(path, out var saved));
        Assert.Equal(Saved with { Maximized = true }, saved);
    });

    [Fact]
    public Task AskToMaximizeAWindowSavedAsMaximized() => WithWindow(Saved with { Maximized = true }, (handle, path) =>
        Assert.True(Place(handle, path).RestoreMaximized));

    [Fact]
    public Task KeepTheStartupSizeForAPositionSavedWithoutOne() => WithWindow(saved: null, (handle, path) =>
    {
        File.WriteAllText(path, """{"X":100,"Y":120}""");
        Assert.True(GetWindowRect(handle, out var startup));

        Place(handle, path);

        Assert.True(GetWindowRect(handle, out var restored));
        Assert.Equal((100, 120), (restored.Left, restored.Top));
        Assert.Equal(
            (startup.Right - startup.Left, startup.Bottom - startup.Top),
            (restored.Right - restored.Left, restored.Bottom - restored.Top));
    });

    // The reported file, with a smaller X so that it also fits the display of a build agent.
    [Fact]
    public Task MoveAWindowSavedAboveTheScreenBackOntoIt() => WithWindow(Saved with { Y = -24, Maximized = true }, (handle, path) =>
    {
        var placement = Place(handle, path);

        Assert.Null(placement.LoadProblem);
        Assert.True(placement.RestoreMaximized);
        Assert.True(GetWindowRect(handle, out var restored));
        Assert.Equal((Saved.X, (int)SystemParameters.WorkArea.Top), (restored.Left, restored.Top));
    });

    [Theory]
    [InlineData("""{"X":1000000,"Y":1000000,"Width":640,"Height":400}""")]
    [InlineData("""{"X":100,""")]
    [InlineData("")]
    public Task ReportAndReplaceAnUnusableFile(string contents) => WithWindow(saved: null, (handle, path) =>
    {
        File.WriteAllText(path, contents);

        var placement = Place(handle, path);
        Assert.NotNull(placement.LoadProblem);
        placement.Save();

        Assert.True(WindowLocationFile.TryLoad(path, out var replaced));
        Assert.NotNull(replaced);
        Assert.NotEqual(1000000, replaced.Value.X);
    });

    private static MainWindowPlacement Place(IntPtr handle, string path) => new(
        window: handle,
        path: path,
        titleHeight: 30,
        topTitleInset: 5,
        leftTitleInset: 5,
        rightTitleInset: 100);

    private static Task WithWindow(WindowLocation? saved, Action<IntPtr, string> test) => StaThread.Run(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        var window = new Window { Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            var path = Path.Combine(directory, WindowLocationFile.FileName);
            if (saved is { } location) WindowLocationFile.Save(path, location);

            test(new WindowInteropHelper(window).EnsureHandle(), path);
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    });

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);
}
