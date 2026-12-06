using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Features.DataManagement.ShareDataItem;

// ExpiresAt is in UTC; null for a share without an expiry date
public record ShareDataItemCommand(Guid DataItemId, Guid RequesterId, string RecipientEmail, DateTime? ExpiresAt)
    : ITargetedCommand
{
    AuditTarget ITargetedCommand.Target => new(AuditTargetTypes.DataItem, DataItemId);
}

public class ShareDataItemHandler(
    IDataItemRepository dataItems,
    IPolicyRepository policies,
    IMembershipRepository memberships,
    IUserRepository users,
    IClearanceRepository clearances,
    IShareRepository shares,
    IUnitOfWork unitOfWork,
    AuditScope auditScope,
    TimeProvider timeProvider)
    : ICommandHandler<ShareDataItemCommand, Result<Guid>>
{
    private readonly IDataItemRepository _dataItems = dataItems;
    private readonly IPolicyRepository _policies = policies;
    private readonly IMembershipRepository _memberships = memberships;
    private readonly IUserRepository _users = users;
    private readonly IClearanceRepository _clearances = clearances;
    private readonly IShareRepository _shares = shares;
    private readonly IUnitOfWork _unitOfWork = unitOfWork;
    private readonly AuditScope _auditScope = auditScope;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<Result<Guid>> Handle(
        ShareDataItemCommand command,
        CancellationToken cancellationToken)
    {
        var dataItem = await _dataItems.GetByIdAsync(command.DataItemId, cancellationToken);
        if (dataItem is null) return Result.Failure<Guid>(DataItemErrors.NotFound);

        // S1: anyone but the owner (a member of its organization, for a classified item) sees "not found"
        var membership = await FindRequesterMembershipAsync(dataItem, command.RequesterId, cancellationToken);
        if (!dataItem.IsShareableBy(command.RequesterId, membership))
            return Result.Failure<Guid>(DataItemErrors.NotFound);

        var recipient = await FindRecipientAsync(dataItem, command.RecipientEmail, cancellationToken);
        if (recipient is null) return Result.Failure<Guid>(ShareErrors.InvalidRecipient);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var created = Share.Create(dataItem.Id, recipient.Id, dataItem.OwnerUserId, now, command.ExpiresAt);
        if (created.IsFailure) return Result.Failure<Guid>(created.Error);

        if (await _shares.HasActiveAsync(dataItem.Id, recipient.Id, now, cancellationToken))
            return Result.Failure<Guid>(ShareErrors.AlreadyShared);

        _shares.Add(created.Value);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(created.Value.Id);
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

    // ADR-0031: an unknown email, the owner themselves and, for a classified item, a recipient whose clearance
    // does not allow reading it (S2) all give null, so the caller cannot tell them apart
    private async Task<User?> FindRecipientAsync(DataItem dataItem, string recipientEmail, CancellationToken ct)
    {
        var recipient = await _users.GetByEmailAsync(recipientEmail, ct);
        if (recipient is null || recipient.Id == dataItem.OwnerUserId) return null;
        if (dataItem.PolicyId is not Guid policyId) return recipient;

        var recipientClearances = await _clearances.ListForUserAsync(recipient.Id, ct);
        var isCleared = recipientClearances.Any(c => c.Allows(policyId, dataItem.ClassificationPriority!.Value));
        return isCleared ? recipient : null;
    }
}
