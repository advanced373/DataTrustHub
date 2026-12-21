namespace DataTrustHub.Domain.Access;

// The answer to an access request: permit, or deny with a denial reason
public sealed record AccessDecision
{
    private AccessDecision(string? denialReason) => DenialReason = denialReason;

    // One of DenialReasons; null when the access is permitted
    public string? DenialReason { get; }

    public bool IsPermitted => DenialReason is null;

    public static readonly AccessDecision Permit = new(denialReason: null);

    public static AccessDecision Deny(string denialReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(denialReason);
        return new AccessDecision(denialReason);
    }
}
