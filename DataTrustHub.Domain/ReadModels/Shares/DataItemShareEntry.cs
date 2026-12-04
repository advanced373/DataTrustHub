namespace DataTrustHub.Domain.ReadModels.Shares;

// An active share of a data item, as its owner sees it. RecipientEmail is null when the recipient's account
// is gone; the times are UTC
public sealed record DataItemShareEntry(
    Guid ShareId,
    string? RecipientEmail,
    DateTime SharedAt,
    DateTime? ExpiresAt);
