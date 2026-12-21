using DataTrustHub.Domain.ReadModels.DataItems;
using Microsoft.EntityFrameworkCore;

namespace DataTrustHub.Infrastructure.Persistance.ReadModels;

// Projects straight to the read models in SQL, untracked; the read and delete rules are the SQL forms in
// DataAccess, so no item is filtered on the client. The clock gives the read rule its now (UTC), against
// which a share is active
internal sealed class DataItemQueries(DContext db, TimeProvider timeProvider) : IDataItemQueries
{
    public async Task<IReadOnlyList<DataItemListEntry>> ListReadableAsync(
        Guid requesterId,
        CancellationToken cancellationToken)
    {
        var deletable = db.DataItems.DeletableBy(db, requesterId);
        return await (
                from item in db.DataItems.AsNoTracking().VisibleTo(db, requesterId, Now)
                join owner in db.Users on item.OwnerUserId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                join policy in db.Policies on item.PolicyId equals policy.Id into policies
                from policy in policies.DefaultIfEmpty()
                orderby item.Name
                select new DataItemListEntry(
                    item.Id,
                    item.Name,
                    item.Size,
                    item.SecurityMarking,
                    item.ClassificationPriority,
                    item.PolicyId,
                    policy == null ? null : policy.Name,
                    owner == null ? null : owner.Email,
                    item.OwnerUserId == requesterId,
                    deletable.Any(candidate => candidate.Id == item.Id)))
            .ToListAsync(cancellationToken);
    }

    // Facts only, no read rule: the access decision applies it (ADR-0032). The content column is not selected
    public Task<DataItemAccessAttributes?> FindAccessAttributesAsync(
        Guid dataItemId,
        Guid requesterId,
        CancellationToken cancellationToken)
    {
        var readAt = Now;
        var unrevokedShares = db.Shares.Where(share =>
            share.DataItemId == dataItemId && share.RecipientUserId == requesterId && share.RevokedAt == null);

        return db.DataItems.AsNoTracking()
            .Where(item => item.Id == dataItemId)
            .Select(item => new DataItemAccessAttributes(
                item.OwnerUserId,
                item.PolicyId,
                item.ClassificationPriority,
                item.IsDeleted,
                db.Policies
                    .Where(policy => policy.Id == item.PolicyId)
                    .Select(policy => (Guid?)policy.OrganizationId)
                    .FirstOrDefault(),
                db.Clearances
                    .Where(clearance => clearance.UserId == requesterId && clearance.PolicyId == item.PolicyId)
                    .Max(clearance => (int?)clearance.ClassificationLevel.Priority),
                unrevokedShares.Any(),
                unrevokedShares
                    .OrderBy(share => share.ExpiresAt != null)
                    .ThenByDescending(share => share.ExpiresAt)
                    .Select(share => share.ExpiresAt)
                    .FirstOrDefault(),
                readAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<ReadableDataItem?> FindReadableAsync(
        Guid dataItemId,
        Guid requesterId,
        CancellationToken cancellationToken)
    {
        var deletable = db.DataItems.DeletableBy(db, requesterId);
        return (
                from candidate in db.DataItems.AsNoTracking().VisibleTo(db, requesterId, Now)
                where candidate.Id == dataItemId
                join policy in db.Policies on candidate.PolicyId equals policy.Id into policies
                from policy in policies.DefaultIfEmpty()
                select new ReadableDataItem(
                    candidate.Id,
                    candidate.Name,
                    candidate.Size,
                    candidate.SecurityMarking,
                    candidate.Content,
                    candidate.ClassificationPriority,
                    policy == null ? null : policy.Name,
                    policy == null ? null : policy.OrganizationId,
                    candidate.OwnerUserId == requesterId,
                    deletable.Any(other => other.Id == candidate.Id)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // UTC, as the share times are stored
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;
}
