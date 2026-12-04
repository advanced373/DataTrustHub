using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.ReadModels.Shares;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.DataManagement.ListDataItemShares;

public record ListDataItemSharesQuery(Guid DataItemId, Guid RequesterId);

public class ListDataItemSharesHandler(
    IDataItemRepository dataItems,
    IPolicyRepository policies,
    IMembershipRepository memberships,
    IShareQueries shareQueries)
    : IQueryHandler<ListDataItemSharesQuery, Result<IReadOnlyList<DataItemShareSummary>>>
{
    private readonly IDataItemRepository _dataItems = dataItems;
    private readonly IPolicyRepository _policies = policies;
    private readonly IMembershipRepository _memberships = memberships;
    private readonly IShareQueries _shareQueries = shareQueries;

    // Who may revoke the item's shares may list them (S1); anyone else, a missing or a deleted item answers
    // "not found", so no item is revealed. The aggregates are loaded for the check only, never saved
    public async Task<Result<IReadOnlyList<DataItemShareSummary>>> Handle(
        ListDataItemSharesQuery query,
        CancellationToken cancellationToken)
    {
        var dataItem = await _dataItems.GetByIdAsync(query.DataItemId, cancellationToken);
        if (dataItem is null) return Result.Failure<IReadOnlyList<DataItemShareSummary>>(DataItemErrors.NotFound);

        var membership = await FindRequesterMembershipAsync(dataItem, query.RequesterId, cancellationToken);
        if (!dataItem.IsShareableBy(query.RequesterId, membership))
            return Result.Failure<IReadOnlyList<DataItemShareSummary>>(DataItemErrors.NotFound);

        var entries = await _shareQueries.ListActiveForDataItemAsync(dataItem.Id, cancellationToken);
        return Result.Success<IReadOnlyList<DataItemShareSummary>>(entries.Select(ToSummary).ToList());
    }

    // A classified item's organization is its policy's; a personal item, or a policy gone, has none
    private async Task<Membership?> FindRequesterMembershipAsync(DataItem dataItem, Guid requesterId, CancellationToken ct)
    {
        if (dataItem.PolicyId is not Guid policyId) return null;

        var policy = await _policies.GetByIdAsync(policyId, ct);
        if (policy is null) return null;

        return await _memberships.GetAsync(requesterId, policy.OrganizationId, ct);
    }

    private static DataItemShareSummary ToSummary(DataItemShareEntry entry) =>
        new(entry.ShareId, entry.RecipientEmail, entry.SharedAt, entry.ExpiresAt);
}
