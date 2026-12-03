namespace DataTrustHub.Services.Api;

// Request and response shapes of the DataTrustHub API (DataTrustHub.Features endpoints)

internal sealed record CredentialsRequest(string Email, string Password);

internal sealed record CreateOrganizationRequest(string Name);

internal sealed record RenameOrganizationRequest(string Name);

internal sealed record FindUserByEmailRequest(string Email);

// Role is Member or Guest
internal sealed record AddMemberRequest(Guid UserId, string Role);

// Role is Member or OrgAdmin
internal sealed record ChangeMemberRoleRequest(string Role);

internal sealed record AppointOrganizationAdminRequest(Guid UserId);

internal sealed record CreatePolicyRequest(string Name);

internal sealed record RenamePolicyRequest(string Name);

internal sealed record CreateClearanceRequest(
    Guid UserId, Guid PolicyId, string Name, string ClassificationLevelName, int ClassificationLevelPriority);

// The user and policy of a clearance never change; only its name and classification level do (ADR-0029)
internal sealed record UpdateClearanceRequest(string Name, string ClassificationLevelName, int ClassificationLevelPriority);

// ExpiresAt is in UTC; null means the share never expires (ADR-0015)
internal sealed record ShareDataItemRequest(string RecipientEmail, DateTime? ExpiresAt);

internal sealed record LoginResponse(string Token);

internal sealed record UserCreatedResponse(Guid UserId);

// Register answers 202 with the registration request's id; the account waits for approval (ADR-0026)
internal sealed record RegistrationRequestCreatedResponse(Guid RegistrationRequestId);

internal sealed record DataItemCreatedResponse(Guid DataItemId);

internal sealed record ShareCreatedResponse(Guid ShareId);

// What the classification badge shows: personal items have no priority
public interface IClassifiedItem
{
    string SecurityMarking { get; }

    int? ClassificationPriority { get; }
}

// A data item the user may read; policy fields are null for a personal item. CanDelete says whether the
// user may delete it (D5'), IsOwner whether they uploaded it
public sealed record DataItemResponse(
    Guid Id,
    string Name,
    long Size,
    string SecurityMarking,
    int? ClassificationPriority,
    Guid? PolicyId,
    string? PolicyName,
    string? OwnerEmail,
    bool IsOwner,
    bool CanDelete) : IClassifiedItem;

// An active share of one of the user's data items; SharedAt and ExpiresAt are in UTC, ExpiresAt null when
// the share never expires
public sealed record ShareResponse(Guid ShareId, string RecipientEmail, DateTime SharedAt, DateTime? ExpiresAt);

// A data item shared with the user through an active share; policy fields are null for a personal item.
// SharedAt and ExpiresAt are in UTC, ExpiresAt null when the share never expires
public sealed record SharedDataItemResponse(
    Guid ShareId,
    Guid DataItemId,
    string Name,
    long Size,
    string SecurityMarking,
    int? ClassificationPriority,
    string? PolicyName,
    string OwnerEmail,
    DateTime SharedAt,
    DateTime? ExpiresAt) : IClassifiedItem;

// What the user may classify an upload as: all levels, and the policies they are cleared on
public sealed record ClassificationOptionsResponse(
    IReadOnlyList<ClassificationLevelOption> Levels,
    IReadOnlyList<ClassificationPolicyOption> Policies);

public sealed record ClassificationLevelOption(string Name, int Priority);

// MaxPriority is the user's highest clearance level on the policy
public sealed record ClassificationPolicyOption(Guid PolicyId, string PolicyName, string OrganizationName, int MaxPriority);

// One item with its content, base64-encoded by the API
public sealed record DataItemContentResponse(Guid Id, string Name, string? Content);

internal sealed record OrganizationCreatedResponse(Guid OrganizationId);

internal sealed record MembershipCreatedResponse(Guid MembershipId);

internal sealed record PolicyCreatedResponse(Guid PolicyId);

internal sealed record ClearanceCreatedResponse(Guid ClearanceId);

public sealed record AccountResponse(Guid Id, string Email, string Role);

// A pending registration request; RequestedAt and ExpiresAt are in UTC
public sealed record RegistrationRequestResponse(Guid Id, string Email, DateTime RequestedAt, DateTime ExpiresAt);

public sealed record OrganizationResponse(Guid Id, string Name);

// One of the signed-in user's memberships, with the organization it is in
public sealed record MyOrganizationResponse(Guid OrganizationId, string OrganizationName, Guid MembershipId, string Role);

public sealed record MemberResponse(Guid MembershipId, Guid UserId, string Email, string Role);

// Role is the user's membership role in the organization, or null when they are not in it
public sealed record UserByEmailResponse(Guid UserId, string Email, bool IsMember, string? Role);

public sealed record PolicyResponse(Guid Id, string Name, Guid OrganizationId);

public sealed record ClearanceResponse(
    Guid Id, string Name, Guid UserId, Guid PolicyId, string ClassificationLevelName, int ClassificationLevelPriority);

// What the organization admin fills in to grant a clearance
public sealed record ClearanceGrant(Guid UserId, Guid PolicyId, string Name, string LevelName, int LevelPriority);

// What the organization admin fills in to change a clearance
public sealed record ClearanceChange(string Name, string LevelName, int LevelPriority);

// One audit record of the audit trail. OccurredAt is in UTC; ActorEmail is null for an anonymous action
// (ActorUserId null too) or an account that no longer exists
public sealed record AuditRecordResponse(
    Guid Id,
    DateTime OccurredAt,
    Guid? ActorUserId,
    string? ActorEmail,
    string Action,
    string? TargetType,
    Guid? TargetId,
    string Outcome,
    string? ErrorCode);

// The optional filters of the audit trail; From and To are an inclusive range in UTC
public sealed record AuditRecordFilter(Guid? UserId, string? Action, DateTime? From, DateTime? To);

// Covers SharedKernel.Error (description), ValidationError (errors) and ProblemDetails (detail) bodies
internal sealed record ApiError(string? Code, string? Description, string? Detail, ApiError[]? Errors);
