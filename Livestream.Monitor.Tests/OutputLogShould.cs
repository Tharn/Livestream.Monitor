using System;
using System.Linq;
using Livestream.Monitor.Core.Utility;
using Xunit;

namespace Livestream.Monitor.Tests;

public class OutputLogShould
{
    private static string[] Lines(string text) => text.Split(new[] { Environment.NewLine }, StringSplitOptions.None);

    private static string AppendAll(string text, int count, int headLines, int tailLines, string prefix = "line")
    {
        for (var i = 1; i <= count; i++) text = OutputLog.AppendLine(text, prefix + i, headLines, tailLines);
        return text;
    }

    [Fact]
    public void KeepAllLinesWithinTheLimit()
    {
        var text = AppendAll("start", 4, headLines: 1, tailLines: 4);

        Assert.Equal(new[] { "start", "line1", "line2", "line3", "line4" }, Lines(text));
    }

    [Fact]
    public void KeepTheFirstAndMostRecentLines()
    {
        var text = AppendAll("start", 10, headLines: 2, tailLines: 3);

        Assert.Equal(new[] { "start", "line1", OutputLog.TrimmedMarker, "line8", "line9", "line10" }, Lines(text));
    }

    [Fact]
    public void StayBoundedOverLongOutput()
    {
        var text = AppendAll("start", 5000, OutputLog.HeadLines, OutputLog.TailLines);
        var lines = Lines(text);

        Assert.Equal(OutputLog.HeadLines + 1 + OutputLog.TailLines, lines.Length);
        Assert.Single(lines, line => line == OutputLog.TrimmedMarker);
        Assert.Equal("start", lines[0]);
        Assert.Equal("line5000", lines.Last());
    }

    [Fact]
    public void StartFromEmptyText()
    {
        Assert.Equal("first", OutputLog.AppendLine(null, "first"));
        Assert.Equal("first", OutputLog.AppendLine("", "first"));
    }
}
