using System.Net.Http.Headers;
using System.Net.Http.Json;
using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Model;
using DataTrustHub.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DataTrustHub.Features.Tests.DataManagement.Helpers;

// An owner of a data item and their client, with the organization and policy of a classified item (null for a personal one)
internal sealed record SharedItemScenario(
    HttpClient Owner, Guid OwnerId, Guid ItemId, Guid? OrganizationId, Guid? PolicyId, HttpClient? OrgAdmin);

/// <summary>
/// Creates owners, recipients and data items through the API for the share and revoke tests (#3, ADR-0015,
/// ADR-0031), and reads the stored shares.
/// </summary>
internal static class ShareSetup
{
    internal const string EmailDomain = "@example.com";
    internal const int InternalPriority = 1;
    internal const int ConfidentialPriority = 2;
    internal const int SecretPriority = 3;

    private const string UploadEndpoint = "/data/upload";
    private const string DataItemsEndpoint = "/data";
    private const string FileField = "file";
    private const string FileName = "shared.txt";
    private const string PlainText = "text/plain";
    private const string PolicyIdField = "policyId";
    private const string LevelPriorityField = "levelPriority";
    private const string LevelNamePrefix = "Level ";

    internal static string SharesEndpoint(Guid itemId) => $"{DataItemsEndpoint}/{itemId}/shares";

    internal static string ShareEndpoint(Guid itemId, Guid shareId) => $"{SharesEndpoint(itemId)}/{shareId}";

    internal static string DataItemEndpoint(Guid itemId) => $"{DataItemsEndpoint}/{itemId}";

    internal static string Email(string name) => $"{name}{EmailDomain}";

    internal static Task<HttpResponseMessage> PostShareAsync(HttpClient caller, Guid itemId, string? recipientEmail, DateTime? expiresAt = null) =>
        caller.PostAsJsonAsync(SharesEndpoint(itemId), new { RecipientEmail = recipientEmail, ExpiresAt = expiresAt });

    // Fails the test at once when the share is refused, so a broken setup does not pass as Guid.Empty
    internal static async Task<Guid> ShareAsync(HttpClient owner, Guid itemId, string recipientEmail, DateTime? expiresAt = null)
    {
        var response = await PostShareAsync(owner, itemId, recipientEmail, expiresAt);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ShareDataItemResponse>())!.ShareId;
    }

    internal static Task<HttpResponseMessage> DeleteShareAsync(HttpClient caller, Guid itemId, Guid shareId) =>
        caller.DeleteAsync(ShareEndpoint(itemId, shareId));

    // A new user who uploads a personal item
    internal static async Task<SharedItemScenario> CreatePersonalItemAsync(ApiFactory factory, string prefix)
    {
        var (owner, ownerId) = await MembershipSetup.CreateUserAsync(factory, $"{prefix}_owner");
        return new SharedItemScenario(owner, ownerId, await UploadAsync(owner, null, null), null, null, null);
    }

    // A new user, member of a new organization and cleared Secret on its policy, who uploads a Confidential item there
    internal static async Task<SharedItemScenario> CreateClassifiedItemAsync(ApiFactory factory, string prefix)
    {
        var admin = await TestUsers.CreateClientAsync(factory, Email($"{prefix}_admin"), UserRoles.Admin);
        var (owner, ownerId) = await MembershipSetup.CreateUserAsync(factory, $"{prefix}_owner");
        var (organizationId, orgAdmin, policyId) = await AdminSetup.CreatePolicyWithOrgAdminAsync(factory, admin, $"{prefix} policy");
        await AdminSetup.AddMemberAndGrantClearanceAsync(orgAdmin, organizationId, ownerId, policyId, LevelName(SecretPriority), SecretPriority);
        var itemId = await UploadAsync(owner, policyId, ConfidentialPriority);
        return new SharedItemScenario(owner, ownerId, itemId, organizationId, policyId, orgAdmin);
    }

    // A new user; on a classified item's organization they become a member cleared at the given level (C5)
    internal static async Task<(HttpClient Client, Guid UserId, string Email)> CreateRecipientAsync(
        ApiFactory factory, SharedItemScenario scenario, string name, int? clearancePriority = null)
    {
        var (client, userId) = await MembershipSetup.CreateUserAsync(factory, name);
        if (clearancePriority is int priority)
            await AdminSetup.AddMemberAndGrantClearanceAsync(
                scenario.OrgAdmin!, scenario.OrganizationId!.Value, userId, scenario.PolicyId!.Value, LevelName(priority), priority);
        return (client, userId, Email(name));
    }

    internal static async Task<Guid> UploadAsync(HttpClient client, Guid? policyId, int? levelPriority)
    {
        var file = new ByteArrayContent("shared"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue(PlainText);
        var form = new MultipartFormDataContent { { file, FileField, FileName } };
        if (policyId is not null) form.Add(new StringContent(policyId.ToString()!), PolicyIdField);
        if (levelPriority is not null) form.Add(new StringContent(levelPriority.ToString()!), LevelPriorityField);
        var response = await client.PostAsync(UploadEndpoint, form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AddDataItemResponse>())!.DataItemId;
    }

    // Stores a share directly, without the use case, e.g. one that has already expired
    internal static async Task<Guid> SeedShareAsync(
        ApiFactory factory, Guid itemId, Guid recipientId, Guid ownerId, DateTime sharedAt, DateTime? expiresAt)
    {
        using var scope = factory.Services.CreateScope();
        var share = Share.Create(itemId, recipientId, ownerId, sharedAt, expiresAt).Value;
        scope.ServiceProvider.GetRequiredService<IShareRepository>().Add(share);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        return share.Id;
    }

    internal static async Task<List<DbShare>> StoredSharesAsync(ApiFactory factory, Guid itemId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DContext>().Shares.AsNoTracking()
            .Where(s => s.DataItemId == itemId).ToListAsync();
    }

    // Removes the policy row directly, as if the policy no longer existed (deleting a policy ignores its data items)
    internal static async Task RemovePolicyAsync(ApiFactory factory, Guid policyId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DContext>();
        db.Policies.Remove(await db.Policies.SingleAsync(p => p.Id == policyId));
        await db.SaveChangesAsync();
    }

    // Removes the user's membership row directly, without the use cases (so the clearances stay, C7 is not under test)
    internal static async Task RemoveMembershipAsync(ApiFactory factory, Guid userId, Guid organizationId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DContext>();
        db.Memberships.Remove(await db.Memberships.SingleAsync(m => m.UserId == userId && m.OrganizationId == organizationId));
        await db.SaveChangesAsync();
    }

    internal static async Task<List<DbAuditRecord>> StoredAuditRecordsAsync(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DContext>().AuditRecords.AsNoTracking().ToListAsync();
    }

    // The audit records a request added: the trail before it, compared with the trail after it
    internal static async Task<List<DbAuditRecord>> AuditRecordsAddedByAsync(ApiFactory factory, Func<Task<HttpResponseMessage>> request)
    {
        var before = (await StoredAuditRecordsAsync(factory)).Select(r => r.Id).ToHashSet();
        await request();
        return (await StoredAuditRecordsAsync(factory)).Where(r => !before.Contains(r.Id)).ToList();
    }

    private static string LevelName(int priority) => $"{LevelNamePrefix}{priority}";

    internal sealed record ShareDataItemResponse(Guid ShareId);

    private sealed record AddDataItemResponse(Guid DataItemId);
}
