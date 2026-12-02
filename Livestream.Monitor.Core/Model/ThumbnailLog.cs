using System;
using System.IO;

namespace Livestream.Monitor.Model
{
    /// <summary>
    /// Appends one timestamped line per call to a text file, to find out why a preview picture does or does not
    /// update. The file is never trimmed. A line which cannot be written is dropped, so logging never disturbs the app.
    /// </summary>
    public sealed class ThumbnailLog(string path)
    {
        public const string FileName = "thumbnails.log";

        private readonly string path = path ?? throw new ArgumentNullException(nameof(path));
        private readonly object gate = new();

        public void Write(string line)
        {
            try
            {
                lock (gate)
                {
                    var directory = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
                }
            }
            catch (Exception)
            {
                // Logging is only a troubleshooting aid.
            }
        }
    }
}
