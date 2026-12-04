using DataTrustHub.Domain.ReadModels.Shares;
using DataTrustHub.Infrastructure.Persistance.Model;
using Microsoft.EntityFrameworkCore;

namespace DataTrustHub.Infrastructure.Persistance.ReadModels;

// Projects straight to the read models in SQL, untracked. Only active shares (S5) are kept, against now (UTC)
// from the clock; Shared with me also applies the read rule's SQL form (DataAccess.VisibleTo), so a share of a
// deleted item, or of a classified item the recipient's clearances do not allow, is not listed
internal sealed class ShareQueries(DContext db, TimeProvider timeProvider) : IShareQueries
{
    public async Task<IReadOnlyList<SharedWithMeEntry>> ListSharedWithAsync(
        Guid recipientId,
        CancellationToken cancellationToken)
    {
        var now = Now;
        return await (
                from share in ActiveAt(now).Where(share => share.RecipientUserId == recipientId)
                join item in db.DataItems.AsNoTracking().VisibleTo(db, recipientId, now)
                    on share.DataItemId equals item.Id
                join owner in db.Users on item.OwnerUserId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                join policy in db.Policies on item.PolicyId equals policy.Id into policies
                from policy in policies.DefaultIfEmpty()
                orderby share.SharedAt descending
                select new SharedWithMeEntry(
                    share.Id,
                    item.Id,
                    item.Name,
                    item.Size,
                    item.SecurityMarking,
                    item.ClassificationPriority,
                    policy == null ? null : policy.Name,
                    owner == null ? null : owner.Email,
                    share.SharedAt,
                    share.ExpiresAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DataItemShareEntry>> ListActiveForDataItemAsync(
        Guid dataItemId,
        CancellationToken cancellationToken) =>
        await (
                from share in ActiveAt(Now).Where(share => share.DataItemId == dataItemId)
                join recipient in db.Users on share.RecipientUserId equals recipient.Id into recipients
                from recipient in recipients.DefaultIfEmpty()
                orderby share.SharedAt descending
                select new DataItemShareEntry(
                    share.Id,
                    recipient == null ? null : recipient.Email,
                    share.SharedAt,
                    share.ExpiresAt))
            .ToListAsync(cancellationToken);

    // Share.IsActiveAt in its SQL form: not revoked and not expired at now
    private IQueryable<DbShare> ActiveAt(DateTime now) =>
        db.Shares.AsNoTracking()
            .Where(share => share.RevokedAt == null && (share.ExpiresAt == null || share.ExpiresAt > now));

    // UTC, as the share times are stored
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;
}
