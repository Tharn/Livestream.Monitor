using System;
using System.Runtime;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Livestream.Monitor.WPF.Core;

/// <summary>
/// Runs a full garbage collection, including compaction of the large object heap, at moments where the short pause
/// goes unnoticed: when the window is minimized and when a stream or VOD has been handed to the player. .NET frees
/// memory lazily, so pictures of pages browsed earlier would otherwise stay in memory while the app sits in the tray.
/// </summary>
public static class MemoryCleanup
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(10);
    private static int queued;
    private static DateTime lastRun = DateTime.MinValue;

    /// <summary>Queues one cleanup for when the app is idle. Safe to call from any thread.</summary>
    public static void Request()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted) return;
        if (Interlocked.Exchange(ref queued, 1) == 1) return;

        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Run));
    }

    private static void Run()
    {
        Interlocked.Exchange(ref queued, 0);

        // Starting several streams in a row needs one cleanup, not one each.
        var now = DateTime.UtcNow;
        if (now - lastRun < MinimumInterval) return;
        lastRun = now;

        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
        // Decoded pictures release their native memory in finalizers; the second collection frees what they held.
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
