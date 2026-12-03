using System.Net;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance.Model;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ShareSetup;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0015) through the API: DELETE /data/{id}/shares/{shareId}. The owner revokes an active share of their
// data item; everything the caller may not revoke answers 404 Share.NotFound (S1). Every test uses users and
// items of its own
public class RevokeShareTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ShareNotFoundCode = "Share.NotFound";
    private const string ShareNotFoundMessage = "The share was not found.";
    private const string RevokeShareAction = "RevokeShare";
    private const string SucceededOutcome = "Succeeded";
    private const string RejectedOutcome = "Rejected";

    // --- AC11: the owner revokes an active share ---

    // The exact RevokedAt from the TimeProvider: ShareCommandHandlerTests. A classified item's owner who is a member
    // revokes: RevokeShare_Classified_RecordsTheActorTargetAndPolicyOrganization (outcome Succeeded)
    [Fact]
    public async Task RevokeShare_OwnerRevokesActiveShare_Returns204AndStoresRevokedAtNow()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_ok");
        var before = DateTime.UtcNow;

        var response = await DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId);

        var after = DateTime.UtcNow;
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var revokedAt = Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).RevokedAt;
        Assert.NotNull(revokedAt);
        Assert.InRange(revokedAt.Value, before, after);
    }

    // --- AC12 (S1): everything else answers 404 Share.NotFound ---

    [Fact]
    public async Task RevokeShare_RecipientIsNotTheOwner_Returns404AndKeepsTheShare()
    {
        var (scenario, shareId, recipient) = await CreateSharedPersonalItemAsync("revoke_by_recipient");

        var response = await DeleteShareAsync(recipient, scenario.ItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
        await AssertNotRevokedAsync(scenario.ItemId);
    }

    [Fact]
    public async Task RevokeShare_ShareOfAnotherItemOfTheSameOwner_Returns404()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_wrong_item");
        var otherItemId = await UploadAsync(scenario.Owner, null, null);

        var response = await DeleteShareAsync(scenario.Owner, otherItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
        await AssertNotRevokedAsync(scenario.ItemId);
    }

    [Fact]
    public async Task RevokeShare_MissingShare_Returns404()
    {
        var scenario = await CreatePersonalItemAsync(factory, "revoke_missing_share");

        var response = await DeleteShareAsync(scenario.Owner, scenario.ItemId, Guid.NewGuid());

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
    }

    [Fact]
    public async Task RevokeShare_MissingItem_Returns404()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_missing_item");

        var response = await DeleteShareAsync(scenario.Owner, Guid.NewGuid(), shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
    }

    [Fact]
    public async Task RevokeShare_AlreadyRevoked_Returns404AndKeepsTheFirstRevocation()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_twice");
        (await DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId)).EnsureSuccessStatusCode();
        var firstRevocation = Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).RevokedAt;

        var response = await DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
        Assert.Equal(firstRevocation, Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).RevokedAt);
    }

    [Fact]
    public async Task RevokeShare_DeletedItem_Returns404()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_deleted_item");
        (await scenario.Owner.DeleteAsync(DataItemEndpoint(scenario.ItemId))).EnsureSuccessStatusCode();

        var response = await DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
    }

    [Fact]
    public async Task RevokeShare_ClassifiedOwnerNoLongerMember_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "revoke_not_member");
        var recipient = await CreateRecipientAsync(factory, scenario, "revoke_not_member_recipient", SecretPriority);
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);
        await RemoveMembershipAsync(factory, scenario.OwnerId, scenario.OrganizationId!.Value);

        var response = await DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
        await AssertNotRevokedAsync(scenario.ItemId);
    }

    [Fact]
    public async Task RevokeShare_ClassifiedOrgAdminWhoIsNotOwner_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "revoke_orgadmin");
        var recipient = await CreateRecipientAsync(factory, scenario, "revoke_orgadmin_recipient", SecretPriority);
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var response = await DeleteShareAsync(scenario.OrgAdmin!, scenario.ItemId, shareId);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, ShareNotFoundCode, ShareNotFoundMessage);
        await AssertNotRevokedAsync(scenario.ItemId);
    }

    [Fact]
    public async Task RevokeShare_Anonymous_Returns401()
    {
        var response = await DeleteShareAsync(factory.CreateClient(), Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- AC13: audited, with the data item as target and the organization of a classified item ---

    [Fact]
    public async Task RevokeShare_Classified_RecordsTheActorTargetAndPolicyOrganization()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "revoke_audit_classified");
        var recipient = await CreateRecipientAsync(factory, scenario, "revoke_audit_classified_recipient", SecretPriority);
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var records = await AuditRecordsAddedByAsync(factory, () => DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, SucceededOutcome, null, scenario.ItemId);
        Assert.Equal(scenario.OrganizationId, record.OrganizationId);
    }

    [Fact]
    public async Task RevokeShare_Personal_RecordsTheTargetWithoutOrganization()
    {
        var (scenario, shareId, _) = await CreateSharedPersonalItemAsync("revoke_audit_personal");

        var records = await AuditRecordsAddedByAsync(factory, () => DeleteShareAsync(scenario.Owner, scenario.ItemId, shareId));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, SucceededOutcome, null, scenario.ItemId);
        Assert.Null(record.OrganizationId);
    }

    [Fact]
    public async Task RevokeShare_MissingShare_RecordsRejectedWithTheTarget()
    {
        var scenario = await CreatePersonalItemAsync(factory, "revoke_audit_missing");

        var records = await AuditRecordsAddedByAsync(factory, () => DeleteShareAsync(scenario.Owner, scenario.ItemId, Guid.NewGuid()));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, RejectedOutcome, ShareNotFoundCode, scenario.ItemId);
    }

    // --- helpers ---

    // A personal item of a new owner, shared with a new recipient
    private async Task<(Helpers.SharedItemScenario Scenario, Guid ShareId, HttpClient Recipient)> CreateSharedPersonalItemAsync(string prefix)
    {
        var scenario = await CreatePersonalItemAsync(factory, prefix);
        var recipient = await CreateRecipientAsync(factory, scenario, $"{prefix}_recipient");
        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);
        return (scenario, shareId, recipient.Client);
    }

    private async Task AssertNotRevokedAsync(Guid itemId) =>
        Assert.Null(Assert.Single(await StoredSharesAsync(factory, itemId)).RevokedAt);

    private static void AssertRecord(DbAuditRecord record, Guid actorUserId, string outcome, string? errorCode, Guid itemId) =>
        Assert.Equal(
            (RevokeShareAction, (Guid?)actorUserId, outcome, errorCode, (string?)AuditTargetTypes.DataItem, (Guid?)itemId),
            (record.Action, record.ActorUserId, record.Outcome, record.ErrorCode, record.TargetType, record.TargetId));
}
