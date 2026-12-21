namespace DataTrustHub.Domain.Access;

// A clearance as an access decision sees it: a policy and the priority of the level held on it
public sealed record AccessClearance(Guid PolicyId, int Priority)
{
    // The one comparison of a clearance with a classification. A missing priority is never allowed (fail closed)
    public bool Allows(Guid policyId, int? priority) => PolicyId == policyId && Priority >= priority;
}
