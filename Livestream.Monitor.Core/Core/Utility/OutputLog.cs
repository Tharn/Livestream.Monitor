using System;
using System.Collections.Generic;

namespace Livestream.Monitor.Core.Utility;

/// <summary>
/// Keeps launcher output to a bounded size. The first lines (launch message and command) and the most recent lines are
/// kept; the lines in between are replaced by a single marker line.
/// </summary>
public static class OutputLog
{
    public const int HeadLines = 3;
    public const int TailLines = 500;
    public const string TrimmedMarker = "[... earlier output removed ...]";

    public static string AppendLine(string text, string line, int headLines = HeadLines, int tailLines = TailLines)
    {
        if (headLines < 0) throw new ArgumentOutOfRangeException(nameof(headLines));
        if (tailLines < 1) throw new ArgumentOutOfRangeException(nameof(tailLines));

        var appended = string.IsNullOrEmpty(text) ? line : text + Environment.NewLine + line;
        var lines = appended.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        if (lines.Length <= headLines + tailLines) return appended;

        var bodyStart = headLines;
        if (lines[bodyStart] == TrimmedMarker) bodyStart++;
        var bodyLength = lines.Length - bodyStart;
        if (bodyLength <= tailLines) return appended;

        var kept = new List<string>(headLines + 1 + tailLines);
        for (var i = 0; i < headLines; i++) kept.Add(lines[i]);
        kept.Add(TrimmedMarker);
        for (var i = lines.Length - tailLines; i < lines.Length; i++) kept.Add(lines[i]);
        return string.Join(Environment.NewLine, kept);
    }
}
