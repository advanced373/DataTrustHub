namespace DataTrustHub.Domain.Access;

// A share that is not revoked, as an access decision sees it; ExpiresAt is in UTC, null without an expiry date
public sealed record AccessShare(DateTime? ExpiresAt)
{
    // The one comparison of a share's expiry with the time: at the expiry itself the share no longer counts
    public bool IsActiveAt(DateTime now) => ExpiresAt is null || ExpiresAt > now;
}
