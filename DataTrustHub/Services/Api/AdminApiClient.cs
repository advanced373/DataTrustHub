using System.Globalization;
using Microsoft.AspNetCore.WebUtilities;

namespace DataTrustHub.Services.Api;

public interface IAdminApiClient
{
    Task<ApiResult<Guid>> CreateAccountAsync(string email, string password, CancellationToken cancellationToken);

    Task<ApiResult<IReadOnlyList<AccountResponse>>> ListAccountsAsync(CancellationToken cancellationToken);

    Task<ApiResult<bool>> DeleteAccountAsync(Guid accountId, CancellationToken cancellationToken);

    // The pending registration requests, oldest first (ADR-0026)
    Task<ApiResult<IReadOnlyList<RegistrationRequestResponse>>> ListRegistrationRequestsAsync(CancellationToken cancellationToken);

    // Creates the user from the registration request; the value is the new user's id
    Task<ApiResult<Guid>> ApproveRegistrationRequestAsync(Guid registrationRequestId, CancellationToken cancellationToken);

    Task<ApiResult<bool>> RejectRegistrationRequestAsync(Guid registrationRequestId, CancellationToken cancellationToken);

    Task<ApiResult<Guid>> CreateOrganizationAsync(string name, CancellationToken cancellationToken);

    Task<ApiResult<IReadOnlyList<OrganizationResponse>>> ListOrganizationsAsync(CancellationToken cancellationToken);

    Task<ApiResult<OrganizationResponse>> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    // The organization keeps its id, memberships and policies; the name stays unique (O1)
    Task<ApiResult<bool>> RenameOrganizationAsync(Guid organizationId, string name, CancellationToken cancellationToken);

    Task<ApiResult<bool>> DeleteOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    // The platform admin appoints an organization's first organization admin
    Task<ApiResult<Guid>> AppointOrganizationAdminAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    // The tenant-level audit trail, newest first; only ids, action names and times go in the query string (ADR-0019)
    Task<ApiResult<IReadOnlyList<AuditRecordResponse>>> ListAuditRecordsAsync(
        AuditRecordFilter filter, CancellationToken cancellationToken);

    // Organization-scoped calls: any signed-in user may make them, the API checks the caller's membership

    Task<ApiResult<IReadOnlyList<MyOrganizationResponse>>> ListMyOrganizationsAsync(CancellationToken cancellationToken);

    Task<ApiResult<bool>> LeaveOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<ApiResult<IReadOnlyList<MemberResponse>>> ListMembersAsync(Guid organizationId, CancellationToken cancellationToken);

    // The email travels in the request body, never in the URL (ADR-0019)
    Task<ApiResult<UserByEmailResponse>> FindUserByEmailAsync(Guid organizationId, string email, CancellationToken cancellationToken);

    Task<ApiResult<Guid>> AddMemberAsync(Guid organizationId, Guid userId, string role, CancellationToken cancellationToken);

    Task<ApiResult<bool>> ChangeMemberRoleAsync(Guid organizationId, Guid userId, string role, CancellationToken cancellationToken);

    Task<ApiResult<bool>> RemoveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    Task<ApiResult<IReadOnlyList<PolicyResponse>>> ListPoliciesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<ApiResult<Guid>> CreatePolicyAsync(Guid organizationId, string name, CancellationToken cancellationToken);

    Task<ApiResult<PolicyResponse>> GetPolicyAsync(Guid organizationId, Guid policyId, CancellationToken cancellationToken);

    // The name stays unique within the organization (P2)
    Task<ApiResult<bool>> RenamePolicyAsync(
        Guid organizationId, Guid policyId, string name, CancellationToken cancellationToken);

    Task<ApiResult<bool>> DeletePolicyAsync(Guid organizationId, Guid policyId, CancellationToken cancellationToken);

    // userId and policyId optionally narrow the list; only ids go in the query string (ADR-0019)
    Task<ApiResult<IReadOnlyList<ClearanceResponse>>> ListClearancesAsync(
        Guid organizationId, Guid? userId, Guid? policyId, CancellationToken cancellationToken);

    Task<ApiResult<Guid>> GrantClearanceAsync(Guid organizationId, ClearanceGrant grant, CancellationToken cancellationToken);

    Task<ApiResult<ClearanceResponse>> GetClearanceAsync(
        Guid organizationId, Guid clearanceId, CancellationToken cancellationToken);

    // Changes the clearance's name and classification level; never one's own clearance (C8)
    Task<ApiResult<bool>> UpdateClearanceAsync(
        Guid organizationId, Guid clearanceId, ClearanceChange change, CancellationToken cancellationToken);

    Task<ApiResult<bool>> RevokeClearanceAsync(Guid organizationId, Guid clearanceId, CancellationToken cancellationToken);

    // The organization's audit trail, newest first; only ids, action names and times go in the query string (ADR-0019)
    Task<ApiResult<IReadOnlyList<AuditRecordResponse>>> ListOrganizationAuditRecordsAsync(
        Guid organizationId, AuditRecordFilter filter, CancellationToken cancellationToken);
}

internal sealed class AdminApiClient(HttpClient httpClient) : IAdminApiClient
{
    public async Task<ApiResult<Guid>> CreateAccountAsync(
        string email, string password, CancellationToken cancellationToken)
    {
        var result = await PostAsync<CredentialsRequest, UserCreatedResponse>(
            ApiRoutes.AdminAccounts, new CredentialsRequest(email, password), cancellationToken);

        return result.Map(response => response.UserId);
    }

    public async Task<ApiResult<Guid>> CreateOrganizationAsync(string name, CancellationToken cancellationToken)
    {
        var result = await PostAsync<CreateOrganizationRequest, OrganizationCreatedResponse>(
            ApiRoutes.AdminOrganizations, new CreateOrganizationRequest(name), cancellationToken);

        return result.Map(response => response.OrganizationId);
    }

    public Task<ApiResult<IReadOnlyList<AccountResponse>>> ListAccountsAsync(CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<AccountResponse>>(ApiRoutes.AdminAccounts, cancellationToken);

    public Task<ApiResult<bool>> DeleteAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.AdminAccountById, accountId), cancellationToken);

    public Task<ApiResult<IReadOnlyList<RegistrationRequestResponse>>> ListRegistrationRequestsAsync(
        CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<RegistrationRequestResponse>>(ApiRoutes.AdminRegistrationRequests, cancellationToken);

    public async Task<ApiResult<Guid>> ApproveRegistrationRequestAsync(
        Guid registrationRequestId, CancellationToken cancellationToken)
    {
        var result = await ApiRequest.SendAsync<UserCreatedResponse>(
            token => httpClient.PostAsync(
                string.Format(ApiRoutes.AdminApproveRegistrationRequest, registrationRequestId), null, token),
            cancellationToken);

        return result.Map(response => response.UserId);
    }

    // The API answers 204 No Content
    public Task<ApiResult<bool>> RejectRegistrationRequestAsync(
        Guid registrationRequestId, CancellationToken cancellationToken) =>
        ApiRequest.SendWithoutContentAsync(
            token => httpClient.PostAsync(
                string.Format(ApiRoutes.AdminRejectRegistrationRequest, registrationRequestId), null, token),
            cancellationToken);

    public Task<ApiResult<IReadOnlyList<OrganizationResponse>>> ListOrganizationsAsync(CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<OrganizationResponse>>(ApiRoutes.AdminOrganizations, cancellationToken);

    public Task<ApiResult<OrganizationResponse>> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        GetAsync<OrganizationResponse>(string.Format(ApiRoutes.AdminOrganizationById, organizationId), cancellationToken);

    public Task<ApiResult<bool>> RenameOrganizationAsync(
        Guid organizationId, string name, CancellationToken cancellationToken) =>
        PutAsync(
            string.Format(ApiRoutes.AdminOrganizationById, organizationId),
            new RenameOrganizationRequest(name),
            cancellationToken);

    public Task<ApiResult<bool>> DeleteOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.AdminOrganizationById, organizationId), cancellationToken);

    public async Task<ApiResult<Guid>> AppointOrganizationAdminAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        var result = await PostAsync<AppointOrganizationAdminRequest, MembershipCreatedResponse>(
            string.Format(ApiRoutes.AdminOrganizationAdmins, organizationId),
            new AppointOrganizationAdminRequest(userId),
            cancellationToken);

        return result.Map(response => response.MembershipId);
    }

    public Task<ApiResult<IReadOnlyList<AuditRecordResponse>>> ListAuditRecordsAsync(
        AuditRecordFilter filter, CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<AuditRecordResponse>>(WithAuditFilter(ApiRoutes.AdminAuditRecords, filter), cancellationToken);

    // Organization-scoped calls (ADR-0014): the API answers 404 Organization.NotFound to a caller without
    // the needed membership in the organization

    public Task<ApiResult<IReadOnlyList<MyOrganizationResponse>>> ListMyOrganizationsAsync(CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<MyOrganizationResponse>>(ApiRoutes.MyOrganizations, cancellationToken);

    public Task<ApiResult<bool>> LeaveOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.MyMembership, organizationId), cancellationToken);

    public Task<ApiResult<IReadOnlyList<MemberResponse>>> ListMembersAsync(
        Guid organizationId, CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<MemberResponse>>(string.Format(ApiRoutes.OrganizationMembers, organizationId), cancellationToken);

    public Task<ApiResult<UserByEmailResponse>> FindUserByEmailAsync(
        Guid organizationId, string email, CancellationToken cancellationToken) =>
        PostAsync<FindUserByEmailRequest, UserByEmailResponse>(
            string.Format(ApiRoutes.OrganizationFindUserByEmail, organizationId),
            new FindUserByEmailRequest(email),
            cancellationToken);

    public async Task<ApiResult<Guid>> AddMemberAsync(
        Guid organizationId, Guid userId, string role, CancellationToken cancellationToken)
    {
        var result = await PostAsync<AddMemberRequest, MembershipCreatedResponse>(
            string.Format(ApiRoutes.OrganizationMembers, organizationId),
            new AddMemberRequest(userId, role),
            cancellationToken);

        return result.Map(response => response.MembershipId);
    }

    public Task<ApiResult<bool>> ChangeMemberRoleAsync(
        Guid organizationId, Guid userId, string role, CancellationToken cancellationToken) =>
        PutAsync(
            string.Format(ApiRoutes.OrganizationMemberRole, organizationId, userId),
            new ChangeMemberRoleRequest(role),
            cancellationToken);

    public Task<ApiResult<bool>> RemoveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.OrganizationMember, organizationId, userId), cancellationToken);

    public Task<ApiResult<IReadOnlyList<PolicyResponse>>> ListPoliciesAsync(
        Guid organizationId, CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<PolicyResponse>>(string.Format(ApiRoutes.OrganizationPolicies, organizationId), cancellationToken);

    public async Task<ApiResult<Guid>> CreatePolicyAsync(
        Guid organizationId, string name, CancellationToken cancellationToken)
    {
        var result = await PostAsync<CreatePolicyRequest, PolicyCreatedResponse>(
            string.Format(ApiRoutes.OrganizationPolicies, organizationId),
            new CreatePolicyRequest(name),
            cancellationToken);

        return result.Map(response => response.PolicyId);
    }

    public Task<ApiResult<PolicyResponse>> GetPolicyAsync(
        Guid organizationId, Guid policyId, CancellationToken cancellationToken) =>
        GetAsync<PolicyResponse>(string.Format(ApiRoutes.OrganizationPolicy, organizationId, policyId), cancellationToken);

    public Task<ApiResult<bool>> RenamePolicyAsync(
        Guid organizationId, Guid policyId, string name, CancellationToken cancellationToken) =>
        PutAsync(
            string.Format(ApiRoutes.OrganizationPolicy, organizationId, policyId),
            new RenamePolicyRequest(name),
            cancellationToken);

    public Task<ApiResult<bool>> DeletePolicyAsync(Guid organizationId, Guid policyId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.OrganizationPolicy, organizationId, policyId), cancellationToken);

    public Task<ApiResult<IReadOnlyList<ClearanceResponse>>> ListClearancesAsync(
        Guid organizationId, Guid? userId, Guid? policyId, CancellationToken cancellationToken)
    {
        var filters = new Dictionary<string, string?>
        {
            [ApiRoutes.UserIdParameter] = userId?.ToString(),
            [ApiRoutes.PolicyIdParameter] = policyId?.ToString()
        };
        var route = QueryHelpers.AddQueryString(
            string.Format(ApiRoutes.OrganizationClearances, organizationId),
            filters.Where(filter => filter.Value is not null));

        return GetAsync<IReadOnlyList<ClearanceResponse>>(route, cancellationToken);
    }

    public async Task<ApiResult<Guid>> GrantClearanceAsync(
        Guid organizationId, ClearanceGrant grant, CancellationToken cancellationToken)
    {
        var request = new CreateClearanceRequest(
            grant.UserId, grant.PolicyId, grant.Name, grant.LevelName, grant.LevelPriority);
        var result = await PostAsync<CreateClearanceRequest, ClearanceCreatedResponse>(
            string.Format(ApiRoutes.OrganizationClearances, organizationId), request, cancellationToken);

        return result.Map(response => response.ClearanceId);
    }

    public Task<ApiResult<ClearanceResponse>> GetClearanceAsync(
        Guid organizationId, Guid clearanceId, CancellationToken cancellationToken) =>
        GetAsync<ClearanceResponse>(string.Format(ApiRoutes.OrganizationClearance, organizationId, clearanceId), cancellationToken);

    public Task<ApiResult<bool>> UpdateClearanceAsync(
        Guid organizationId, Guid clearanceId, ClearanceChange change, CancellationToken cancellationToken) =>
        PutAsync(
            string.Format(ApiRoutes.OrganizationClearance, organizationId, clearanceId),
            new UpdateClearanceRequest(change.Name, change.LevelName, change.LevelPriority),
            cancellationToken);

    public Task<ApiResult<bool>> RevokeClearanceAsync(Guid organizationId, Guid clearanceId, CancellationToken cancellationToken) =>
        DeleteAsync(string.Format(ApiRoutes.OrganizationClearance, organizationId, clearanceId), cancellationToken);

    public Task<ApiResult<IReadOnlyList<AuditRecordResponse>>> ListOrganizationAuditRecordsAsync(
        Guid organizationId, AuditRecordFilter filter, CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<AuditRecordResponse>>(
            WithAuditFilter(string.Format(ApiRoutes.OrganizationAuditRecords, organizationId), filter),
            cancellationToken);

    // The filters that are set, as query parameters; times in the round-trip format, in UTC
    private static string WithAuditFilter(string route, AuditRecordFilter filter)
    {
        var filters = new Dictionary<string, string?>
        {
            [ApiRoutes.UserIdParameter] = filter.UserId?.ToString(),
            [ApiRoutes.ActionParameter] = filter.Action,
            [ApiRoutes.FromParameter] = filter.From?.ToUniversalTime().ToString(ApiRoutes.TimeFormat, CultureInfo.InvariantCulture),
            [ApiRoutes.ToParameter] = filter.To?.ToUniversalTime().ToString(ApiRoutes.TimeFormat, CultureInfo.InvariantCulture)
        };

        return QueryHelpers.AddQueryString(route, filters.Where(parameter => parameter.Value is not null));
    }

    private Task<ApiResult<TResponse>> GetAsync<TResponse>(string route, CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<TResponse>(token => httpClient.GetAsync(route, token), cancellationToken);

    private Task<ApiResult<bool>> DeleteAsync(string route, CancellationToken cancellationToken) =>
        ApiRequest.SendWithoutContentAsync(token => httpClient.DeleteAsync(route, token), cancellationToken);

    private Task<ApiResult<TResponse>> PostAsync<TRequest, TResponse>(
        string route, TRequest request, CancellationToken cancellationToken) =>
        ApiRequest.SendAsync<TResponse>(
            token => httpClient.PostAsJsonAsync(route, request, token),
            cancellationToken);

    // For endpoints that answer 204 No Content, such as a role change or a rename
    private Task<ApiResult<bool>> PutAsync<TRequest>(
        string route, TRequest request, CancellationToken cancellationToken) =>
        ApiRequest.SendWithoutContentAsync(
            token => httpClient.PutAsJsonAsync(route, request, token),
            cancellationToken);
}
