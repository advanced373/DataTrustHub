using System.Net;
using System.Net.Http.Json;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ShareSetup;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0015) through the API: GET /data/{id}/shares, listing an item's shares. Who may revoke the item's shares
// may list them (S1, DataItem.IsShareableBy); anyone else gets 404 DataItem.NotFound. That revoked and expired
// shares are left out runs on SQL Server (ShareQueriesSqlServerTests). Every test uses users and items of its own
public class ListDataItemSharesTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string DataItemNotFoundCode = "DataItem.NotFound";
    private const string DataItemNotFoundMessage = "The data item was not found.";

    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);
    private static readonly DateTime ExpiresAt = DateTime.UtcNow.Date.AddDays(7);

    // --- AC6: the owner gets the item's active shares ---

    [Fact]
    public async Task ListDataItemShares_Owner_Returns200WithTheShare()
    {
        var scenario = await CreatePersonalItemAsync(factory, "lis_owner");
        var recipient = await CreateRecipientAsync(factory, scenario, "lis_owner_recipient");
        var before = DateTime.UtcNow;
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email, ExpiresAt);
        var after = DateTime.UtcNow;

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single((await response.Content.ReadFromJsonAsync<List<DataItemShareResponse>>())!);
        Assert.Equal((shareId, (string?)recipient.Email, (DateTime?)ExpiresAt), (entry.ShareId, entry.RecipientEmail, entry.ExpiresAt));
        Assert.InRange(entry.SharedAt, before, after);
    }

    [Fact]
    public async Task ListDataItemShares_SeveralShares_NewestSharedFirst()
    {
        var scenario = await CreatePersonalItemAsync(factory, "lis_order");
        var (_, firstId) = await MembershipSetup.CreateUserAsync(factory, "lis_order_first");
        var (_, secondId) = await MembershipSetup.CreateUserAsync(factory, "lis_order_second");
        var newer = await SeedShareAsync(factory, scenario.ItemId, firstId, scenario.OwnerId, DateTime.UtcNow - OneHour, null);
        var older = await SeedShareAsync(factory, scenario.ItemId, secondId, scenario.OwnerId, DateTime.UtcNow - OneHour * 2, null);

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        var entries = (await response.Content.ReadFromJsonAsync<List<DataItemShareResponse>>())!;
        Assert.Equal([newer, older], entries.Select(entry => entry.ShareId));
    }

    // A classified item's owner who is still a member of its organization may list
    [Fact]
    public async Task ListDataItemShares_ClassifiedOwnerWhoIsMember_Returns200()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "lis_classified");
        var recipient = await CreateRecipientAsync(factory, scenario, "lis_classified_recipient", SecretPriority);
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(shareId, Assert.Single((await response.Content.ReadFromJsonAsync<List<DataItemShareResponse>>())!).ShareId);
    }

    // --- AC7: anyone else, a missing or a deleted item → 404 DataItem.NotFound ---

    [Fact]
    public async Task ListDataItemShares_Recipient_Returns404()
    {
        var scenario = await CreatePersonalItemAsync(factory, "lis_by_recipient");
        var recipient = await CreateRecipientAsync(factory, scenario, "lis_by_recipient_recipient");
        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var response = await GetSharesAsync(recipient.Client, scenario.ItemId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ListDataItemShares_MissingItem_Returns404()
    {
        var (caller, _) = await MembershipSetup.CreateUserAsync(factory, "lis_missing");

        var response = await GetSharesAsync(caller, Guid.NewGuid());

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ListDataItemShares_DeletedItem_Returns404()
    {
        var scenario = await CreatePersonalItemAsync(factory, "lis_deleted");
        (await scenario.Owner.DeleteAsync(DataItemEndpoint(scenario.ItemId))).EnsureSuccessStatusCode();

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ListDataItemShares_ClassifiedOwnerNoLongerMember_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "lis_not_member");
        await RemoveMembershipAsync(factory, scenario.OwnerId, scenario.OrganizationId!.Value);

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ListDataItemShares_ClassifiedPolicyGone_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "lis_policy_gone");
        var recipient = await CreateRecipientAsync(factory, scenario, "lis_policy_gone_recipient", SecretPriority);
        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);
        await RemovePolicyAsync(factory, scenario.PolicyId!.Value);

        var response = await GetSharesAsync(scenario.Owner, scenario.ItemId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ListDataItemShares_ClassifiedOrgAdminWhoIsNotOwner_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "lis_orgadmin");

        var response = await GetSharesAsync(scenario.OrgAdmin!, scenario.ItemId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    // --- AC8 ---

    [Fact]
    public async Task ListDataItemShares_Anonymous_Returns401()
    {
        var response = await GetSharesAsync(factory.CreateClient(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- helpers ---

    private static Task<HttpResponseMessage> GetSharesAsync(HttpClient caller, Guid itemId) =>
        caller.GetAsync(SharesEndpoint(itemId));

    private sealed record DataItemShareResponse(Guid ShareId, string? RecipientEmail, DateTime SharedAt, DateTime? ExpiresAt);
}
