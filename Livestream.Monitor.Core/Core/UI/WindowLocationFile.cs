using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Livestream.Monitor.Core.UI;

/// <summary>
/// The bounds of a window in virtual-screen coordinates when neither minimized nor maximized, and whether it was
/// maximized. Files saved by earlier versions hold only the top-left corner, which leaves the size at zero.
/// </summary>
internal readonly record struct WindowLocation(
    [property: JsonRequired] int X,
    [property: JsonRequired] int Y,
    int Width = 0,
    int Height = 0,
    bool Maximized = false)
{
    [JsonIgnore]
    public bool HasSize => Width > 0 && Height > 0;
}

internal static class WindowLocationFile
{
    public const string FileName = "window-position.json";

    /// <summary>Returns false when the position file is inaccessible and must be preserved.</summary>
    public static bool TryLoad(string path, out WindowLocation? location)
    {
        location = null;
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            location = JsonSerializer.Deserialize<WindowLocation?>(file);
            return true;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void Save(string path, WindowLocation location)
    {
        var temporaryPath = $"{path}.{Path.GetRandomFileName()}";
        bool created = false;
        try
        {
            new FileInfo(path).Directory?.Create();

            using (var file = File.Open(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(file, location);
            }

            // Allow concurrent readers while saving window placement.
            const uint ReplaceExisting = 0x1;
            if (!MoveFileEx(temporaryPath, path, ReplaceExisting))
                throw new IOException($"Unable to replace {path}.", Marshal.GetHRForLastWin32Error());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!created) return;

            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                // Saving the placement is optional, so ignore a temporary file that cannot be deleted.
            }
        }
    }

    // .NET Framework's File.Move cannot replace an existing file.
    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);
}
