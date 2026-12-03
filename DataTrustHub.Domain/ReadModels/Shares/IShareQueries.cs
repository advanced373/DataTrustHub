namespace DataTrustHub.Domain.ReadModels.Shares;

// The read side of shares (ADR-0012 step 4, ADR-0015): every method projects straight to a read model in SQL
// and keeps only active shares (S5: not revoked, not expired at now, UTC)
public interface IShareQueries
{
    // Shared with me: the recipient's active shares whose data item the read rule (D3″) lets them read,
    // newest first; file content is left out
    Task<IReadOnlyList<SharedWithMeEntry>> ListSharedWithAsync(Guid recipientId, CancellationToken cancellationToken);

    // The active shares of one data item, newest first. No authorization here: the caller checks first that
    // the requester may see them (S1)
    Task<IReadOnlyList<DataItemShareEntry>> ListActiveForDataItemAsync(
        Guid dataItemId,
        CancellationToken cancellationToken);
}
