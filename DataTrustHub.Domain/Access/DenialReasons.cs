namespace DataTrustHub.Domain.Access;

// Why an access was denied (ADR-0032). The codes go to the audit trail only, never to the caller (need-to-know)
public static class DenialReasons
{
    public const string ItemDeleted = "Access.ItemDeleted";

    // Classified, and the subject holds no clearance on its policy
    public const string NoClearance = "Access.NoClearance";

    // Classified, and the subject's clearance on its policy is below its level
    public const string LevelTooLow = "Access.LevelTooLow";

    // Personal, and the subject is neither its owner nor the recipient of an active share of it
    public const string NotOwnerOrRecipient = "Access.NotOwnerOrRecipient";
}
