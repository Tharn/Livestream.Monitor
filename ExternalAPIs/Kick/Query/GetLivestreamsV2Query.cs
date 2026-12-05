using System;

namespace ExternalAPIs.Kick.Query;

/// <summary> Query for the version 2 livestreams endpoint, which lists streams oldest first. </summary>
public class GetLivestreamsV2Query
{
    public int? CategoryId { get; set; }

    /// <summary> Language code (BCP 47, such as en or pt), or null for every language. </summary>
    public string Language { get; set; }

    /// <summary> The next_cursor value of the previous response, or null for the first page. </summary>
    public string Cursor { get; set; }

    public int Limit
    {
        get;
        set
        {
            if (value > RequestConstants.MaxLivestreamsV2RequestLimit || value < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    $"Limit must be between 1 and {RequestConstants.MaxLivestreamsV2RequestLimit}. Value was {value}.");

            field = value;
        }
    } = RequestConstants.MaxLivestreamsV2RequestLimit;
}
