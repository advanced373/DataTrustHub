using DataTrustHub.Domain.ReadModels.Shares;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.DataManagement.ListSharedWithMe;

public record ListSharedWithMeQuery(Guid RequesterId);

public class ListSharedWithMeHandler(IShareQueries shareQueries)
    : IQueryHandler<ListSharedWithMeQuery, Result<IReadOnlyList<SharedDataItemSummary>>>
{
    private readonly IShareQueries _shareQueries = shareQueries;

    // The requester's active shares whose item the read rule (D3″) lets them read, newest first; file content
    // is left out, GET /data/{id} returns it
    public async Task<Result<IReadOnlyList<SharedDataItemSummary>>> Handle(
        ListSharedWithMeQuery query,
        CancellationToken cancellationToken)
    {
        var entries = await _shareQueries.ListSharedWithAsync(query.RequesterId, cancellationToken);
        return Result.Success<IReadOnlyList<SharedDataItemSummary>>(entries.Select(ToSummary).ToList());
    }

    private static SharedDataItemSummary ToSummary(SharedWithMeEntry entry) =>
        new(
            entry.ShareId,
            entry.DataItemId,
            entry.Name,
            entry.Size,
            entry.SecurityMarking,
            entry.ClassificationPriority,
            entry.PolicyName,
            entry.OwnerEmail,
            entry.SharedAt,
            entry.ExpiresAt);
}
