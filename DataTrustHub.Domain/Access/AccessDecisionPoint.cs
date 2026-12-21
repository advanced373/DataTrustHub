namespace DataTrustHub.Domain.Access;

// The policy decision point (ADR-0032), in process: the one C# form of the read rule (D3''). It is pure: the
// attributes and the time come in with the request, and nothing is loaded here
public static class AccessDecisionPoint
{
    // An action without a rule is a programming error, so it throws and nothing is permitted (fail closed)
    public static AccessDecision Decide(AccessRequest request) =>
        request.Action switch
        {
            AccessAction.Read => DecideRead(request),
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Action, null)
        };

    // Deletion wins over every other reason
    private static AccessDecision DecideRead(AccessRequest request)
    {
        if (request.Resource.IsDeleted) return AccessDecision.Deny(DenialReasons.ItemDeleted);

        return request.Resource.PolicyId is Guid policyId
            ? DecideClassifiedRead(request.Subject, policyId, request.Resource.ClassificationPriority)
            : DecidePersonalRead(request.Subject, request.Resource.OwnerUserId, request.Context.Now);
    }

    // Only a clearance counts: the owner and the recipient of a share have no special right (D3'')
    private static AccessDecision DecideClassifiedRead(AccessSubject subject, Guid policyId, int? priority)
    {
        if (subject.Clearances.Any(clearance => clearance.Allows(policyId, priority))) return AccessDecision.Permit;

        return AccessDecision.Deny(subject.Clearances.Any(clearance => clearance.PolicyId == policyId)
            ? DenialReasons.LevelTooLow
            : DenialReasons.NoClearance);
    }

    private static AccessDecision DecidePersonalRead(AccessSubject subject, Guid ownerUserId, DateTime now) =>
        subject.UserId == ownerUserId || subject.Shares.Any(share => share.IsActiveAt(now))
            ? AccessDecision.Permit
            : AccessDecision.Deny(DenialReasons.NotOwnerOrRecipient);
}
