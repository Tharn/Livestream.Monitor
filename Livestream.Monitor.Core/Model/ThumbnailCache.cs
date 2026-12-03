using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs;

namespace Livestream.Monitor.Model
{
    /// <summary>
    /// Keeps downloaded preview pictures as their original compressed bytes (JPEG), not as decoded pixels. Tiles
    /// decode them at their own size when shown. The cache is limited by total size; the least recently used pictures
    /// are dropped first. Requests for a picture that is already downloading share that download.
    /// </summary>
    public sealed class ThumbnailCache
    {
        public const long DefaultMaxBytes = 16 * 1024 * 1024;

        private readonly HttpClient httpClient;
        private readonly long maxBytes;
        private readonly object gate = new();
        private readonly LinkedList<Entry> order = new(); // Most recently used first.
        private readonly Dictionary<string, LinkedListNode<Entry>> entries = new();
        private readonly Dictionary<string, Task<byte[]>> downloads = new();
        private long totalBytes;

        public ThumbnailCache(HttpMessageHandler handler = null, long maxBytes = DefaultMaxBytes)
        {
            if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));

            httpClient = handler == null ? HttpClientExtensions.CreateCompressionHttpClient() : new HttpClient(handler);
            this.maxBytes = maxBytes;
        }

        /// <summary>The cache used by the whole application.</summary>
        public static ThumbnailCache Shared { get; } = new();

        public long TotalBytes
        {
            get { lock (gate) return totalBytes; }
        }

        public int Count
        {
            get { lock (gate) return entries.Count; }
        }

        public bool Contains(string url)
        {
            lock (gate) return url != null && entries.ContainsKey(url);
        }

        /// <summary>
        /// Returns the picture's bytes from the cache, or downloads them. A failed download is not remembered, so the
        /// next request tries again.
        /// </summary>
        public Task<byte[]> GetAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("A picture address is required.", nameof(url));

            TaskCompletionSource<byte[]> download;
            lock (gate)
            {
                if (entries.TryGetValue(url, out var node))
                {
                    order.Remove(node);
                    order.AddFirst(node);
                    return Task.FromResult(node.Value.Bytes);
                }

                if (downloads.TryGetValue(url, out var running)) return running;

                download = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                downloads[url] = download.Task;
            }

            _ = DownloadAsync(url, download);
            return download.Task;
        }

        /// <summary>Drops a picture, for example one replaced by a newer version. A running download is not kept.</summary>
        public void Remove(string url)
        {
            if (url == null) return;

            lock (gate)
            {
                downloads.Remove(url);
                if (entries.TryGetValue(url, out var node)) RemoveNode(node);
            }
        }

        private async Task DownloadAsync(string url, TaskCompletionSource<byte[]> download)
        {
            try
            {
                var bytes = await httpClient.GetByteArrayAsync(url).ConfigureAwait(false);
                lock (gate)
                {
                    // Not kept when the picture was removed while downloading.
                    if (FinishDownload(url, download)) Add(url, bytes);
                }

                download.SetResult(bytes);
            }
            catch (Exception ex)
            {
                lock (gate) FinishDownload(url, download);
                download.SetException(ex);
            }
        }

        private bool FinishDownload(string url, TaskCompletionSource<byte[]> download)
        {
            if (!downloads.TryGetValue(url, out var running) || running != download.Task) return false;

            downloads.Remove(url);
            return true;
        }

        private void Add(string url, byte[] bytes)
        {
            if (bytes.Length > maxBytes) return;
            if (entries.TryGetValue(url, out var existing)) RemoveNode(existing);

            var node = order.AddFirst(new Entry(url, bytes));
            entries[url] = node;
            totalBytes += bytes.Length;

            while (totalBytes > maxBytes && order.Last != null)
                RemoveNode(order.Last);
        }

        private void RemoveNode(LinkedListNode<Entry> node)
        {
            order.Remove(node);
            entries.Remove(node.Value.Url);
            totalBytes -= node.Value.Bytes.Length;
        }

        private sealed record Entry(string Url, byte[] Bytes);
    }
}
