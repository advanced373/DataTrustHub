using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.DataManagement.RevokeShare;

public record RevokeShareCommand(Guid DataItemId, Guid ShareId, Guid RequesterId) : ITargetedCommand
{
    AuditTarget ITargetedCommand.Target => new(AuditTargetTypes.DataItem, DataItemId);
}

public class RevokeShareHandler(
    IDataItemRepository dataItems,
    IPolicyRepository policies,
    IMembershipRepository memberships,
    IShareRepository shares,
    IUnitOfWork unitOfWork,
    AuditScope auditScope,
    TimeProvider timeProvider)
    : ICommandHandler<RevokeShareCommand, Result<Guid>>
{
    private readonly IDataItemRepository _dataItems = dataItems;
    private readonly IPolicyRepository _policies = policies;
    private readonly IMembershipRepository _memberships = memberships;
    private readonly IShareRepository _shares = shares;
    private readonly IUnitOfWork _unitOfWork = unitOfWork;
    private readonly AuditScope _auditScope = auditScope;
    private readonly TimeProvider _timeProvider = timeProvider;

    // Everything the requester may not revoke answers "not found", so no share or item is revealed (S1)
    public async Task<Result<Guid>> Handle(
        RevokeShareCommand command,
        CancellationToken cancellationToken)
    {
        var dataItem = await _dataItems.GetByIdAsync(command.DataItemId, cancellationToken);
        if (dataItem is null) return Result.Failure<Guid>(ShareErrors.NotFound);

        var membership = await FindRequesterMembershipAsync(dataItem, command.RequesterId, cancellationToken);
        if (!dataItem.IsShareableBy(command.RequesterId, membership))
            return Result.Failure<Guid>(ShareErrors.NotFound);

        var share = await _shares.GetByIdAsync(command.ShareId, cancellationToken);
        if (share is null || share.DataItemId != dataItem.Id) return Result.Failure<Guid>(ShareErrors.NotFound);

        // A share already revoked answers ShareErrors.NotFound
        var revoked = share.Revoke(_timeProvider.GetUtcNow().UtcDateTime);
        if (revoked.IsFailure) return Result.Failure<Guid>(revoked.Error);

        await _shares.UpdateAsync(share, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(share.Id);
    }

    // A classified item's organization is its policy's; a personal item, or a policy gone, has none.
    // The audit trail records that organization, which only this use case learns
    private async Task<Membership?> FindRequesterMembershipAsync(DataItem dataItem, Guid requesterId, CancellationToken ct)
    {
        if (dataItem.PolicyId is not Guid policyId) return null;

        var policy = await _policies.GetByIdAsync(policyId, ct);
        if (policy is null) return null;

        _auditScope.SetOrganization(policy.OrganizationId);
        return await _memberships.GetAsync(requesterId, policy.OrganizationId, ct);
    }
}
