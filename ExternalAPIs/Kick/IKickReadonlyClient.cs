using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs.Kick.Dto;
using ExternalAPIs.Kick.Query;

namespace ExternalAPIs.Kick;

public interface IKickReadonlyClient
{
    Task<LivestreamsRoot> GetLivestreams(GetLivestreamsQuery query, CancellationToken cancellationToken = default);

    /// <summary> Version 2 livestreams: cursor paging, oldest stream first, no viewer count sort. </summary>
    Task<LivestreamsV2Root> GetLivestreamsV2(GetLivestreamsV2Query query, CancellationToken cancellationToken = default);

    /// <summary> Version 2 categories, filtered by name when one is given. </summary>
    Task<CategoriesV2Root> SearchCategories(string name, int limit, CancellationToken cancellationToken = default);

    Task<ChannelsRoot> GetChannels(GetChannelsQuery query, CancellationToken cancellationToken = default);

    Task<string> FindProfilePictureUrl(long userId, CancellationToken cancellationToken);

    void SetAccessToken(string token);
}