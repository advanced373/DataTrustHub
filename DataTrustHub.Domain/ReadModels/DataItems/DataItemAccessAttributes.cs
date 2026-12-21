namespace DataTrustHub.Domain.ReadModels.DataItems;

// What an access decision on a data item needs to know about the item and the requester (ADR-0032), without the
// file content. OrganizationId is the organization of its policy while that policy exists, for the audit record.
// RequesterClearancePriority is the priority of the requester's clearance on the item's policy, null without one.
// HasUnrevokedShare tells whether a share of the item to the requester is not revoked; ShareExpiresAt is then the
// expiry of the one that lasts longest, null when it has none. ReadAt is when the attributes were read (UTC)
public sealed record DataItemAccessAttributes(
    Guid OwnerUserId,
    Guid? PolicyId,
    int? ClassificationPriority,
    bool IsDeleted,
    Guid? OrganizationId,
    int? RequesterClearancePriority,
    bool HasUnrevokedShare,
    DateTime? ShareExpiresAt,
    DateTime ReadAt);
