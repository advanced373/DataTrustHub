namespace DataTrustHub.Features.DataManagement.ShareDataItem;

internal static class Constants
{
    internal const string EndpointRoute = "/data/{id:guid}/shares";
    internal const string EndpointTag = "DataManagement";

    // The new share's address, the one RevokeShare answers on: {0} is the data item, {1} the share
    internal const string ShareLocationFormat = "/data/{0}/shares/{1}";

    // Same value as the account and registration validators
    internal const int MaxEmailLength = 256;
}
