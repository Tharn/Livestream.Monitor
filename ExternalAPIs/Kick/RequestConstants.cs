namespace ExternalAPIs.Kick
{
    public static class RequestConstants
    {
        public const string ClientIdHeaderValue = "01JRMWV5PN9TJ2HPFPF5ESY0FV";

        public const string KickApiRoot = "https://api.kick.com/public/v1";
        public const string ChannelsEndpoint = KickApiRoot + "/channels";
        public const string LivestreamsEndpoint = KickApiRoot + "/livestreams";
        public const string CategoriesEndpoint = KickApiRoot + "/categories";

        // Version 2 endpoints. Livestreams v2 pages with a cursor but has no viewer count sort.
        public const string KickApiRootV2 = "https://api.kick.com/public/v2";
        public const string LivestreamsV2Endpoint = KickApiRootV2 + "/livestreams";
        public const string CategoriesV2Endpoint = KickApiRootV2 + "/categories";
        
        public const int MaxRequestLimit = 100;
        public const int MaxLivestreamsV2RequestLimit = 1000;
    }
}