namespace DataTrustHub.Domain.ReadModels.Shares;

// A data item shared with the requester through an active share. PolicyName is null for a personal item,
// OwnerEmail when the owner's account is gone; the times are UTC
public sealed record SharedWithMeEntry(
    Guid ShareId,
    Guid DataItemId,
    string Name,
    long Size,
    string SecurityMarking,
    int? ClassificationPriority,
    string? PolicyName,
    string? OwnerEmail,
    DateTime SharedAt,
    DateTime? ExpiresAt);
