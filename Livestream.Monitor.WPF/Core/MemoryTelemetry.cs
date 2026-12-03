using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using Livestream.Monitor.Model;

namespace Livestream.Monitor.WPF.Core;

/// <summary>
/// TEMPORARY memory diagnostics. Writes one line every 10 seconds and on each VOD or Top Streams screen change to
/// memory-log.txt in the data folder. When a screen closes, a second line follows after a forced full garbage
/// collection: if that "after GC" managed memory or the count of live screens keeps rising, something holds old
/// screens. Remove this class and its calls when done.
/// </summary>
public static class MemoryTelemetry
{
    private const string FileName = "memory-log.txt";
    private static readonly object Gate = new();
    private static readonly Dictionary<string, List<WeakReference>> Tracked = new();
    private static DispatcherTimer timer;
    private static long decodes;
    private static long decodedBytes;
    private static readonly SortedDictionary<string, long> Counters = new(StringComparer.Ordinal);

    public static void Start()
    {
        if (timer != null) return;

        Write($"# Started {DateTime.Now:yyyy-MM-dd HH:mm:ss}. Columns: time | event | working set MB | private MB | managed MB | " +
              "GC gen0/gen1/gen2 | JPEG cache MB (pictures) | decodes so far (MB decoded) | live objects by kind");
        timer = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => Log("tick"),
            Dispatcher.CurrentDispatcher);
        timer.Start();
        Log("start");
    }

    /// <summary>Counts an object as live until it is garbage collected.</summary>
    public static void Track(object instance, string kind)
    {
        if (instance == null) return;

        lock (Gate)
        {
            if (!Tracked.TryGetValue(kind, out var list)) Tracked[kind] = list = new List<WeakReference>();
            list.Add(new WeakReference(instance));
        }
    }

    /// <summary>Adds one to a named counter shown at the end of each line.</summary>
    public static void Count(string name)
    {
        lock (Gate) Counters[name] = Counters.TryGetValue(name, out var value) ? value + 1 : 1;
    }

    public static void CountDecode(int width, int height)
    {
        lock (Gate)
        {
            decodes++;
            decodedBytes += (long)width * height * 4;
        }
    }

    public static void Log(string eventName)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append(" | ");
            line.Append(eventName.PadRight(22)).Append(" | ");
            line.Append(Mb(process.WorkingSet64)).Append(" | ");
            line.Append(Mb(process.PrivateMemorySize64)).Append(" | ");
            line.Append(Mb(GC.GetTotalMemory(false))).Append(" | ");
            line.Append($"{GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}").Append(" | ");
            line.Append($"{Mb(ThumbnailCache.Shared.TotalBytes)} ({ThumbnailCache.Shared.Count})").Append(" | ");

            lock (Gate)
            {
                line.Append($"{decodes} ({Mb(decodedBytes)})").Append(" | ");
                foreach (var pair in Tracked.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    pair.Value.RemoveAll(x => !x.IsAlive);
                    line.Append(pair.Key).Append('=').Append(pair.Value.Count).Append(' ');
                }

                if (Counters.Count > 0) line.Append("| ");
                foreach (var pair in Counters) line.Append(pair.Key).Append('=').Append(pair.Value).Append(' ');
            }

            Write(line.ToString().TrimEnd());
        }
        catch (Exception)
        {
            // Diagnostics must never disturb the app.
        }
    }

    /// <summary>Logs, forces a full garbage collection and logs again, to tell held memory from uncollected garbage.</summary>
    public static void LogWithFullCollection(string eventName)
    {
        Log(eventName);
        // Let the closing screen finish unloading before collecting.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Log(eventName + " after GC");
        }));
    }

    private static string Mb(long bytes) => (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture);

    private static void Write(string line)
    {
        try
        {
            lock (Gate) File.AppendAllText(FileName, line + Environment.NewLine);
        }
        catch (Exception)
        {
        }
    }
}
