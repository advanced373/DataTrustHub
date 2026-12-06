using DataTrustHub.Domain.Memberships;
using DataTrustHub.Infrastructure.Persistance.Model;

namespace DataTrustHub.Infrastructure.Persistance.ReadModels;

// The read rule for data items, shared by the data item read side (#5, ADR-0012 step 4), in its SQL form
// (ADR-0014, ADR-0015, D3''): a non-deleted personal item (no policy) is visible to its owner and to the
// recipient of a share of it that is active at now (Share.IsActiveAt: not revoked, not expired); a
// non-deleted classified item is visible only to holders of a clearance on the item's policy with a
// priority at least the item's, the owner included, and a share of it gives nothing. Personal items match
// no clearance, because their policy is NULL. The Admin role grants nothing here (need-to-know). Internal,
// so no Features handler can call it (ADR-0012 step 5); the equivalence tests reach it through
// InternalsVisibleTo to hold each SQL form against its entity form (#99).
internal static class DataAccess
{
    public static IQueryable<DbDataItem> VisibleTo(
        this IQueryable<DbDataItem> items,
        DContext db,
        Guid userId,
        DateTime now) =>
        items.Where(item => !item.IsDeleted
            && ((item.PolicyId == null
                    && (item.OwnerUserId == userId
                        || db.Shares.Any(share =>
                            share.DataItemId == item.Id
                            && share.RecipientUserId == userId
                            && share.RevokedAt == null
                            && (share.ExpiresAt == null || share.ExpiresAt > now))))
                || db.Clearances.Any(clearance =>
                    clearance.UserId == userId
                    && clearance.PolicyId == item.PolicyId
                    && clearance.ClassificationLevel.Priority >= item.ClassificationPriority)));

    // The delete rule in its SQL form (ADR-0014, D5'), the same as DataItem.MarkDeleted: a personal item,
    // or a classified one whose policy no longer exists, is deletable by its owner only; a classified item
    // by its owner while a member (any role) of its policy's organization, or by an organization admin there
    public static IQueryable<DbDataItem> DeletableBy(this IQueryable<DbDataItem> items, DContext db, Guid userId)
    {
        var orgAdminRole = MembershipRole.OrgAdmin.Name;

        return items.Where(item => !item.IsDeleted
            && ((item.OwnerUserId == userId
                    && (item.PolicyId == null
                        || !db.Policies.Any(policy => policy.Id == item.PolicyId)
                        || db.Memberships.Any(membership =>
                            membership.UserId == userId
                            && db.Policies.Any(policy =>
                                policy.Id == item.PolicyId && policy.OrganizationId == membership.OrganizationId))))
                || db.Memberships.Any(membership =>
                    membership.UserId == userId
                    && membership.Role == orgAdminRole
                    && db.Policies.Any(policy =>
                        policy.Id == item.PolicyId && policy.OrganizationId == membership.OrganizationId))));
    }
}
