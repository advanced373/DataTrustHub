using DataTrustHub.Domain.Access;
using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Shares;
using DataTrustHub.SharedKernel;

namespace DataTrustHub.Domain.DataItems;

// A stored file. Personal items have no policy and are read by their owner and by the holders of an
// active share of them; classified items belong to a policy and a level, and are read only by holders of
// a clearance on that policy at or above the level. The owner has no special right on a classified item,
// and a share gives none either (ADR-0014, ADR-0015, D3''). The read rule is decided by AccessDecisionPoint
// (ADR-0032); its SQL form lives in the read side, and a test keeps both forms in line (ADR-0012). The delete
// rule (D5') also has an SQL form in the read side, for the list's "can delete" flag.
public sealed class DataItem
{
    public const string PersonalMarking = "UNCLASSIFIED";

    // Rebuilds a stored entity; used by the persistence mappers only (internal, visible to Infrastructure)
    internal DataItem(
        Guid id,
        string name,
        long size,
        string? content,
        Guid ownerUserId,
        string securityMarking,
        Guid? policyId,
        int? classificationPriority,
        bool isDeleted)
    {
        Id = id;
        Name = name;
        Size = size;
        Content = content;
        OwnerUserId = ownerUserId;
        SecurityMarking = securityMarking;
        PolicyId = policyId;
        ClassificationPriority = classificationPriority;
        IsDeleted = isDeleted;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public long Size { get; private set; }

    // Base64-encoded file content
    public string? Content { get; private set; }

    public Guid OwnerUserId { get; private set; }

    public string SecurityMarking { get; private set; }

    public Guid? PolicyId { get; private set; }

    public int? ClassificationPriority { get; private set; }

    public bool IsDeleted { get; private set; }

    public bool IsClassified => PolicyId is not null;

    public static DataItem CreatePersonal(string name, long size, string content, Guid ownerUserId) =>
        new(Guid.NewGuid(), name, size, content, ownerUserId, PersonalMarking, null, null, isDeleted: false);

    // The owner may classify only under a policy they hold a clearance on, at most at that clearance's level
    public static Result<DataItem> CreateClassified(
        string name,
        long size,
        string content,
        Guid ownerUserId,
        Guid policyId,
        ClassificationLevel level,
        IEnumerable<Clearance> ownerClearances)
    {
        if (!ownerClearances.Any(c => c.UserId == ownerUserId && c.Allows(policyId, level.Priority)))
            return Result.Failure<DataItem>(DataItemErrors.NotCleared);

        return Result.Success(new DataItem(
            Guid.NewGuid(), name, size, content, ownerUserId, level.Name, policyId, level.Priority, isDeleted: false));
    }

    // A personal item is read by its owner and by the recipient of a share of it that is active at now (UTC);
    // a classified one through a clearance only, owner and share recipients included (D3''). The rule itself is
    // in AccessDecisionPoint; this only gathers the attributes from the entities
    public bool IsReadableBy(
        Guid userId,
        IEnumerable<Clearance> userClearances,
        IEnumerable<Share> userShares,
        DateTime now)
    {
        var clearances = userClearances.Where(c => c.UserId == userId).Select(c => c.ToAccessClearance());
        var shares = userShares
            .Where(share => share.DataItemId == Id && share.RecipientUserId == userId)
            .Select(share => share.ToAccessShare())
            .OfType<AccessShare>();

        var request = new AccessRequest(
            new AccessSubject(userId, clearances.ToList(), shares.ToList()),
            AccessAction.Read,
            new AccessResource(OwnerUserId, PolicyId, ClassificationPriority, IsDeleted),
            new AccessContext(now));

        return AccessDecisionPoint.Decide(request).IsPermitted;
    }

    // Anyone without the right to delete, or a second delete, sees "not found" so nothing is revealed (D5')
    public Result MarkDeleted(Guid requesterId, DeletionRights requesterRights)
    {
        if (IsDeleted || !IsDeletableBy(requesterId, requesterRights)) return Result.Failure(DataItemErrors.NotFound);

        IsDeleted = true;
        return Result.Success();
    }

    // A personal item is deleted by its owner only. A classified item belongs to its organization: its
    // owner deletes it while a member there (any role), and an organization admin there deletes it even
    // without being able to read it. With no organization left (policy gone), only its owner may
    private bool IsDeletableBy(Guid requesterId, DeletionRights requesterRights)
    {
        var isOwner = requesterId == OwnerUserId;
        if (!IsClassified || !requesterRights.ItsOrganizationExists) return isOwner;

        return (isOwner && requesterRights.IsMemberOfItsOrganization) || requesterRights.IsOrgAdminOfItsOrganization;
    }

    // Invariant S1: only the owner shares the item or revokes its shares, never once it is deleted. A classified
    // item belongs to its organization (its policy's organization): its owner shares it only while a member there
    // (any role). requesterMembership is the requester's membership in that organization, or null when they are
    // not a member or the policy no longer exists; it is not used for a personal item
    public bool IsShareableBy(Guid requesterId, Membership? requesterMembership)
    {
        if (IsDeleted || requesterId != OwnerUserId) return false;

        return !IsClassified || requesterMembership is not null;
    }
}
