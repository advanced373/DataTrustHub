namespace DataTrustHub.Domain.Access;

// The question put to the decision point, in the information model of OpenID AuthZEN (ADR-0032): may this
// subject do this action on this resource, in this context. It holds every attribute the decision needs and
// names no kind of resource, so data items are only its first user
public sealed record AccessRequest(
    AccessSubject Subject,
    AccessAction Action,
    AccessResource Resource,
    AccessContext Context);

// Who asks: the user, the clearances they hold, and the shares of this resource given to them that are not
// revoked. Clearances on other policies may be included; they count for nothing
public sealed record AccessSubject(
    Guid UserId,
    IReadOnlyCollection<AccessClearance> Clearances,
    IReadOnlyCollection<AccessShare> Shares);

public enum AccessAction
{
    Read
}

// What is asked for. A resource without a policy is personal; one with a policy is classified at the priority
public sealed record AccessResource(Guid OwnerUserId, Guid? PolicyId, int? ClassificationPriority, bool IsDeleted);

// The circumstances of the request; Now is in UTC
public sealed record AccessContext(DateTime Now);
