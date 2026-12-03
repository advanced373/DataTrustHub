using DataTrustHub.SharedKernel;

namespace DataTrustHub.Domain.Shares;

public static class ShareErrors
{
    // Also the answer for a share already revoked: an ended share looks like a missing one
    public static readonly Error NotFound = Error.NotFound(
        "Share.NotFound",
        "The share was not found.");

    // Invariant S4; a validation error, so the client gets 400 with the reason
    public static readonly Error ExpiryNotAfterSharedAt = new(
        "Share.ExpiryNotAfterSharedAt",
        "A share's expiry date must be later than the moment it is shared.",
        ErrorType.Validation);

    // ADR-0031: one answer for every refused recipient (an unknown email, the owner themselves, or, for a classified
    // item, a recipient whose clearance does not allow reading it), so the answer never says which one it was
    public static readonly Error InvalidRecipient = new(
        "Share.InvalidRecipient",
        "The data item cannot be shared with this recipient.",
        ErrorType.Validation);

    // Invariant S3: at most one active share per data item and recipient
    public static readonly Error AlreadyShared = Error.Conflict(
        "Share.AlreadyShared",
        "The data item is already shared with this recipient.");
}
