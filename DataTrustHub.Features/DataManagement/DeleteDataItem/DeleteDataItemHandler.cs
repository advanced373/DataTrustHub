using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.DataManagement.DeleteDataItem;

public record DeleteDataItemCommand(Guid DataItemId, Guid RequesterId) : ITargetedCommand
{
    AuditTarget ITargetedCommand.Target => new(AuditTargetTypes.DataItem, DataItemId);
}

public class DeleteDataItemHandler(
    IDataItemRepository dataItems,
    IPolicyRepository policies,
    IMembershipRepository memberships,
    IShareRepository shares,
    IUnitOfWork unitOfWork,
    AuditScope auditScope,
    TimeProvider timeProvider)
    : ICommandHandler<DeleteDataItemCommand, Result<Guid>>
{
    private readonly IDataItemRepository _dataItems = dataItems;
    private readonly IPolicyRepository _policies = policies;
    private readonly IMembershipRepository _memberships = memberships;
    private readonly IShareRepository _shares = shares;
    private readonly IUnitOfWork _unitOfWork = unitOfWork;
    private readonly AuditScope _auditScope = auditScope;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<Result<Guid>> Handle(
        DeleteDataItemCommand command,
        CancellationToken cancellationToken)
    {
        var dataItem = await _dataItems.GetByIdAsync(command.DataItemId, cancellationToken);
        if (dataItem is null)
            return Result.Failure<Guid>(DataItemErrors.NotFound);

        // The entity applies D5' and hides items the requester may not delete behind "not found"
        var rights = await GatherDeletionRights(dataItem, command.RequesterId, cancellationToken);
        var deleted = dataItem.MarkDeleted(command.RequesterId, rights);
        if (deleted.IsFailure)
            return Result.Failure<Guid>(deleted.Error);

        // Deleting the item ends all its shares in the same save (ADR-0015); one already revoked keeps its time
        await _dataItems.UpdateAsync(dataItem, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _shares.RevokeAllForDataItemAsync(command.DataItemId, now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(command.DataItemId);
    }

    // A classified item's organization is its policy's; a policy deleted under its items leaves none.
    // The audit trail records that organization, which only this use case learns
    private async Task<DeletionRights> GatherDeletionRights(DataItem dataItem, Guid requesterId, CancellationToken ct)
    {
        if (dataItem.PolicyId is not Guid policyId) return DeletionRights.WithoutOrganization;

        var policy = await _policies.GetByIdAsync(policyId, ct);
        if (policy is null) return DeletionRights.WithoutOrganization;

        _auditScope.SetOrganization(policy.OrganizationId);
        var membership = await _memberships.GetAsync(requesterId, policy.OrganizationId, ct);
        return DeletionRights.InOrganization(membership);
    }
}
