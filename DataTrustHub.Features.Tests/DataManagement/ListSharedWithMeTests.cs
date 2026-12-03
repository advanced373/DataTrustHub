using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ShareSetup;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0015) through the API: GET /data/shared-with-me, Shared with me. Revoked, expired and deleted cases,
// the expiry boundary and the read rule's clearance levels run on SQL Server (ShareQueriesSqlServerTests). Every
// test uses users and items of its own
public class ListSharedWithMeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string SharedWithMeEndpoint = "/data/shared-with-me";
    private const string FileName = "shared.txt";
    private const long FileSize = 6;
    private const string OtherPolicyLevelName = "Secret";
    private const string ClassifiedPrefix = "swm_classified";

    // CreateClassifiedItemAsync names the policy "{prefix} policy" and the owner "{prefix}_owner"
    private const string ClassifiedPolicyName = ClassifiedPrefix + " policy";
    private const string ClassifiedOwnerName = ClassifiedPrefix + "_owner";

    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);
    private static readonly DateTime ExpiresAt = DateTime.UtcNow.Date.AddDays(7);

    // The fields of AC1, in camelCase; no file content
    private static readonly string[] EntryFields =
        ["shareId", "dataItemId", "name", "size", "securityMarking", "classificationPriority", "policyName", "ownerEmail", "sharedAt", "expiresAt"];

    // --- AC1: the entries and their fields ---

    [Fact]
    public async Task ListSharedWithMe_ClassifiedItemSharedWithClearedRecipient_ReturnsTheEntry()
    {
        var scenario = await CreateClassifiedItemAsync(factory, ClassifiedPrefix);
        var recipient = await CreateRecipientAsync(factory, scenario, "swm_classified_recipient", ConfidentialPriority);
        var before = DateTime.UtcNow;
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email, ExpiresAt);
        var after = DateTime.UtcNow;

        var entry = Assert.Single(await ListAsync(recipient.Client));

        var confidential = ClassificationLevel.FindStandard(ConfidentialPriority)!;
        Assert.Equal(
            (shareId, scenario.ItemId, FileName, FileSize, confidential.Name, (int?)ConfidentialPriority, (string?)ClassifiedPolicyName, (string?)Email(ClassifiedOwnerName), (DateTime?)ExpiresAt),
            (entry.ShareId, entry.DataItemId, entry.Name, entry.Size, entry.SecurityMarking, entry.ClassificationPriority, entry.PolicyName, entry.OwnerEmail, entry.ExpiresAt));
        Assert.InRange(entry.SharedAt, before, after);
    }

    [Fact]
    public async Task ListSharedWithMe_PersonalItem_HasNoPolicyNameAndThePersonalMarking()
    {
        var (_, recipient) = await SharePersonalItemAsync("swm_personal");

        var entry = Assert.Single(await ListAsync(recipient.Client));

        Assert.Equal((DataItem.PersonalMarking, (int?)null, (string?)null), (entry.SecurityMarking, entry.ClassificationPriority, entry.PolicyName));
    }

    [Fact]
    public async Task ListSharedWithMe_Entry_HasExactlyTheSpecifiedFieldsAndNoContent()
    {
        var (_, recipient) = await SharePersonalItemAsync("swm_fields");

        var response = await recipient.Client.GetAsync(SharedWithMeEndpoint);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var fields = Assert.Single(json.RootElement.EnumerateArray().ToList()).EnumerateObject().Select(field => field.Name);
        Assert.Equal(EntryFields.Order(), fields.Order());
    }

    [Fact]
    public async Task ListSharedWithMe_SeveralShares_NewestSharedFirst()
    {
        var older = await CreatePersonalItemAsync(factory, "swm_order_older");
        var newer = await CreatePersonalItemAsync(factory, "swm_order_newer");
        var (recipient, recipientId) = await MembershipSetup.CreateUserAsync(factory, "swm_order_recipient");
        var newerShare = await SeedShareAsync(factory, newer.ItemId, recipientId, newer.OwnerId, DateTime.UtcNow - OneHour, null);
        var olderShare = await SeedShareAsync(factory, older.ItemId, recipientId, older.OwnerId, DateTime.UtcNow - OneHour * 2, null);

        var entries = await ListAsync(recipient);

        Assert.Equal([newerShare, olderShare], entries.Select(entry => entry.ShareId));
    }

    // --- AC2: a classified item read through a clearance on another policy is not listed ---

    [Fact]
    public async Task ListSharedWithMe_RecipientClearedOnAnotherPolicyOnly_DoesNotListTheShare()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "swm_other_policy");
        var recipient = await CreateRecipientAsync(factory, scenario, "swm_other_policy_recipient");
        var otherPolicyId = await AdminSetup.CreatePolicyAsync(scenario.OrgAdmin!, "swm_other_policy other", scenario.OrganizationId!.Value);
        await AdminSetup.AddMemberAndGrantClearanceAsync(
            scenario.OrgAdmin!, scenario.OrganizationId.Value, recipient.UserId, otherPolicyId, OtherPolicyLevelName, SecretPriority);
        await SeedShareAsync(factory, scenario.ItemId, recipient.UserId, scenario.OwnerId, DateTime.UtcNow - OneHour, null);

        Assert.Empty(await ListAsync(recipient.Client));
    }

    // --- AC3: only the caller's received shares ---

    [Fact]
    public async Task ListSharedWithMe_Owner_DoesNotListTheSharesTheyGave()
    {
        var (scenario, _) = await SharePersonalItemAsync("swm_giver");

        Assert.Empty(await ListAsync(scenario.Owner));
    }

    [Fact]
    public async Task ListSharedWithMe_AnotherUser_DoesNotSeeSharesReceivedByOthers()
    {
        await SharePersonalItemAsync("swm_other_user");
        var (otherUser, _) = await MembershipSetup.CreateUserAsync(factory, "swm_other_user_bystander");

        Assert.Empty(await ListAsync(otherUser));
    }

    // --- AC4, AC5: empty list, authentication; the route is not taken for GET /data/{id:guid} ---

    [Fact]
    public async Task ListSharedWithMe_NoShares_Returns200WithEmptyList()
    {
        var (caller, _) = await MembershipSetup.CreateUserAsync(factory, "swm_none");

        var response = await caller.GetAsync(SharedWithMeEndpoint);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<List<SharedWithMeResponse>>())!);
    }

    [Fact]
    public async Task ListSharedWithMe_Anonymous_Returns401()
    {
        var response = await factory.CreateClient().GetAsync(SharedWithMeEndpoint);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- helpers ---

    // A personal item of a new owner, shared through the API with a new recipient
    private async Task<(Helpers.SharedItemScenario Scenario, (HttpClient Client, Guid UserId, string Email) Recipient)> SharePersonalItemAsync(string prefix)
    {
        var scenario = await CreatePersonalItemAsync(factory, prefix);
        var recipient = await CreateRecipientAsync(factory, scenario, $"{prefix}_recipient");
        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);
        return (scenario, recipient);
    }

    private static async Task<List<SharedWithMeResponse>> ListAsync(HttpClient caller)
    {
        var response = await caller.GetAsync(SharedWithMeEndpoint);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<SharedWithMeResponse>>())!;
    }

    private sealed record SharedWithMeResponse(
        Guid ShareId,
        Guid DataItemId,
        string Name,
        long Size,
        string SecurityMarking,
        int? ClassificationPriority,
        string? PolicyName,
        string? OwnerEmail,
        DateTime SharedAt,
        DateTime? ExpiresAt);
}
