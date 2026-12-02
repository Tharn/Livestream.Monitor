using System;
using System.IO;
using Livestream.Monitor.Model;
using Xunit;

namespace Livestream.Monitor.Tests.Model;

public sealed class ThumbnailLogShould : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"Livestream.Monitor.Log-{Guid.NewGuid():N}");

    private string LogPath => Path.Combine(directory, ThumbnailLog.FileName);

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void AppendOneTimestampedLinePerCall()
    {
        var sut = new ThumbnailLog(LogPath);

        sut.Write("first");
        sut.Write("second");

        var lines = File.ReadAllLines(LogPath);
        Assert.Equal(2, lines.Length);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} first$", lines[0]);
        Assert.EndsWith(" second", lines[1]);
    }

    [Fact]
    public void CreateTheMissingFolder()
    {
        new ThumbnailLog(LogPath).Write("line");

        Assert.True(File.Exists(LogPath));
    }

    [Fact]
    public void KeepEarlierLinesOfAnOlderRun()
    {
        new ThumbnailLog(LogPath).Write("old run");

        new ThumbnailLog(LogPath).Write("new run");

        Assert.Equal(2, File.ReadAllLines(LogPath).Length);
    }

    [Fact]
    public void DropALineWhichCannotBeWritten()
    {
        Directory.CreateDirectory(LogPath);

        var exception = Record.Exception(() => new ThumbnailLog(LogPath).Write("line"));

        Assert.Null(exception);
    }
}
