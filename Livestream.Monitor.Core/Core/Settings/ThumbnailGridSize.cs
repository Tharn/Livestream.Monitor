using System;
using System.Text.Json.Serialization;

namespace Livestream.Monitor.Core.Settings
{
    /// <summary>
    /// Columns by rows of the thumbnail grid in the VOD browser and Top Streams. One page fills one screen, so the grid
    /// size is also the page size. Every size stays below YouTube's limit of 50 items per request.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ThumbnailGridSize>))]
    public enum ThumbnailGridSize
    {
        Grid6x5,
        Grid5x4,
        Grid4x3,
    }

    public static class ThumbnailGridSizeExtensions
    {
        /// <summary>An unknown value (for example from an edited settings file) is treated as the default 6x5.</summary>
        public static ThumbnailGridSize OrDefault(this ThumbnailGridSize size) =>
            Enum.IsDefined(typeof(ThumbnailGridSize), size) ? size : ThumbnailGridSize.Grid6x5;

        public static int Columns(this ThumbnailGridSize size) => size.OrDefault() switch
        {
            ThumbnailGridSize.Grid5x4 => 5,
            ThumbnailGridSize.Grid4x3 => 4,
            _ => 6,
        };

        public static int Rows(this ThumbnailGridSize size) => size.OrDefault() switch
        {
            ThumbnailGridSize.Grid5x4 => 4,
            ThumbnailGridSize.Grid4x3 => 3,
            _ => 5,
        };

        public static int PageSize(this ThumbnailGridSize size) => size.Columns() * size.Rows();

        /// <summary>Text shown in the grid size box, for example "6x5".</summary>
        public static string Label(this ThumbnailGridSize size) => $"{size.Columns()}x{size.Rows()}";
    }
}
