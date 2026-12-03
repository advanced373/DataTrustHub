using System.Net;
using System.Net.Http.Json;
using System.Text;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance.Model;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ShareSetup;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0015, ADR-0031) through the API: POST /data/{id}/shares. The owner shares a data item read-only with
// one recipient named by email; S1 answers 404, every refused recipient the same 400, S4 a 400 and S3 a 409.
// Every test uses users and items of its own
public class ShareDataItemTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string MediaTypeJson = "application/json";
    private const string DataItemNotFoundCode = "DataItem.NotFound";
    private const string DataItemNotFoundMessage = "The data item was not found.";
    private const string InvalidRecipientCode = "Share.InvalidRecipient";
    private const string InvalidRecipientMessage = "The data item cannot be shared with this recipient.";
    private const string AlreadySharedCode = "Share.AlreadyShared";
    private const string AlreadySharedMessage = "The data item is already shared with this recipient.";
    private const string ExpiryNotAfterSharedAtCode = "Share.ExpiryNotAfterSharedAt";
    private const string ExpiryNotAfterSharedAtMessage = "A share's expiry date must be later than the moment it is shared.";
    private const string ValidationCode = "Validation.General";
    private const string ValidationMessage = "One or more validation errors occurred";
    private const string InvalidEmail = "not-an-email";
    private const int MaxEmailLength = 256;
    private const string ShareDataItemAction = "ShareDataItem";
    private const string SucceededOutcome = "Succeeded";
    private const string RejectedOutcome = "Rejected";

    // AC10b: one instant, written with an offset, in UTC and without an offset
    private const string ExpiryWithOffset = "2099-06-01T12:00:00+02:00";
    private const string ExpiryInUtc = "2099-06-01T12:00:00Z";
    private const string ExpiryWithoutOffset = "2099-06-01T12:00:00";
    private static readonly DateTime ExpiryWithOffsetAsUtc = new(2099, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ExpiryAsWritten = new(2099, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    // --- AC1: the owner shares a personal item ---

    [Fact]
    public async Task ShareDataItem_OwnerOfPersonalItem_StoresTheShareWithEveryField()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_stored");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_stored_recipient");
        var expiresAt = DateTime.UtcNow + OneDay;
        var before = DateTime.UtcNow;

        var shareId = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email, expiresAt);

        var after = DateTime.UtcNow;
        var share = Assert.Single(await StoredSharesAsync(factory, scenario.ItemId));
        Assert.Equal(
            (shareId, recipient.UserId, scenario.OwnerId, (DateTime?)expiresAt, (DateTime?)null),
            (share.Id, share.RecipientUserId, share.SharedByUserId, share.ExpiresAt, share.RevokedAt));
        Assert.InRange(share.SharedAt, before, after);
    }

    [Fact]
    public async Task ShareDataItem_WithoutExpiresAt_StoresTheShareWithoutExpiry()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_no_expiry");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_no_expiry_recipient");

        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.Null(Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).ExpiresAt);
    }

    // --- AC1 + AC10c: 201 with the share id, and the Location header ---

    [Fact]
    public async Task ShareDataItem_OwnerOfPersonalItem_Returns201WithShareIdAndLocation()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_location");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_location_recipient");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var shareId = (await response.Content.ReadFromJsonAsync<ShareDataItemResponse>())!.ShareId;
        Assert.NotEqual(Guid.Empty, shareId);
        Assert.Equal(ShareEndpoint(scenario.ItemId, shareId), response.Headers.Location?.OriginalString);
    }

    // --- AC2 (S1): not the owner, missing or deleted ---

    [Fact]
    public async Task ShareDataItem_CallerIsNotTheOwner_Returns404AndStoresNothing()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_intruder");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_intruder_recipient");
        var (intruder, _) = await MembershipSetup.CreateUserAsync(factory, "share_intruder_caller");

        var response = await PostShareAsync(intruder, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
        Assert.Empty(await StoredSharesAsync(factory, scenario.ItemId));
    }

    [Fact]
    public async Task ShareDataItem_MissingItem_Returns404()
    {
        var (caller, _) = await MembershipSetup.CreateUserAsync(factory, "share_missing_caller");
        await MembershipSetup.CreateUserAsync(factory, "share_missing_recipient");

        var response = await PostShareAsync(caller, Guid.NewGuid(), Email("share_missing_recipient"));

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ShareDataItem_DeletedItem_Returns404()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_deleted");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_deleted_recipient");
        (await scenario.Owner.DeleteAsync(DataItemEndpoint(scenario.ItemId))).EnsureSuccessStatusCode();

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
        Assert.Empty(await StoredSharesAsync(factory, scenario.ItemId));
    }

    // --- AC3 (S1): a classified item's owner shares only while a member of its organization ---

    // The owner who is a member shares: see ShareDataItem_ClassifiedRecipientClearedAtTheItemsLevel_Returns201

    [Fact]
    public async Task ShareDataItem_ClassifiedOwnerNoLongerMember_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_not_member");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_not_member_recipient", SecretPriority);
        await RemoveMembershipAsync(factory, scenario.OwnerId, scenario.OrganizationId!.Value);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
        Assert.Empty(await StoredSharesAsync(factory, scenario.ItemId));
    }

    [Fact]
    public async Task ShareDataItem_ClassifiedPolicyGone_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_policy_gone");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_policy_gone_recipient", SecretPriority);
        await RemovePolicyAsync(factory, scenario.PolicyId!.Value);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ShareDataItem_ClassifiedOrgAdminWhoIsNotOwner_Returns404()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_orgadmin");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_orgadmin_recipient", SecretPriority);

        var response = await PostShareAsync(scenario.OrgAdmin!, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    // --- AC4 (S2): a classified item only with a recipient whose clearance allows reading it ---

    [Fact]
    public async Task ShareDataItem_ClassifiedRecipientClearedAtTheItemsLevel_Returns201()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_equal_level");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_equal_level_recipient", ConfidentialPriority);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ShareDataItem_ClassifiedRecipientClearedBelowTheItemsLevel_Returns400InvalidRecipient()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_lower_level");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_lower_level_recipient", InternalPriority);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, InvalidRecipientCode, InvalidRecipientMessage);
        Assert.Empty(await StoredSharesAsync(factory, scenario.ItemId));
    }

    // --- AC5 (ADR-0031): one answer for every refused recipient ---

    [Fact]
    public async Task ShareDataItem_UnknownEmail_Returns400InvalidRecipient()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_unknown");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, Email("share_unknown_nobody"));

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, InvalidRecipientCode, InvalidRecipientMessage);
    }

    // The bodies are compared whole, so no refused recipient leaks a detail the others do not (the unknown email's
    // body is the expected Share.InvalidRecipient, see above). The owner's own email is written in another case, so
    // the self check runs on the normalized email
    [Fact]
    public async Task ShareDataItem_UnknownSelfAndUncleared_AnswerWithTheSameBody()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_same_body");
        var uncleared = await CreateRecipientAsync(factory, scenario, "share_same_body_recipient");

        var unknown = await PostShareAsync(scenario.Owner, scenario.ItemId, Email("share_same_body_nobody"));
        var self = await PostShareAsync(scenario.Owner, scenario.ItemId, Email("share_same_body_owner").ToUpperInvariant());
        var notCleared = await PostShareAsync(scenario.Owner, scenario.ItemId, uncleared.Email);

        var answers = new[] { unknown, self, notCleared };
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.BadRequest, a.StatusCode));
        var bodies = await Task.WhenAll(answers.Select(a => a.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task ShareDataItem_RecipientEmailInOtherCaseWithSpaces_SharesWithThatRecipient()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_normalized");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_normalized_recipient");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, $"  {recipient.Email.ToUpperInvariant()} ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(recipient.UserId, Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).RecipientUserId);
    }

    // --- AC6 (S3): one active share per item and recipient ---

    [Fact]
    public async Task ShareDataItem_RecipientHoldsAnActiveShare_Returns409()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_twice");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_twice_recipient");
        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.Conflict, AlreadySharedCode, AlreadySharedMessage);
        Assert.Single(await StoredSharesAsync(factory, scenario.ItemId));
    }

    [Fact]
    public async Task ShareDataItem_EarlierShareRevoked_Returns201()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_after_revoke");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_after_revoke_recipient");
        var first = await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);
        (await DeleteShareAsync(scenario.Owner, scenario.ItemId, first)).EnsureSuccessStatusCode();

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, (await StoredSharesAsync(factory, scenario.ItemId)).Count);
    }

    [Fact]
    public async Task ShareDataItem_EarlierShareExpired_Returns201()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_after_expiry");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_after_expiry_recipient");
        var now = DateTime.UtcNow;
        await SeedShareAsync(factory, scenario.ItemId, recipient.UserId, scenario.OwnerId, now - OneDay - OneDay, now - OneDay);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // --- AC7 (S4): the expiry date is later than now ---

    [Fact]
    public async Task ShareDataItem_ExpiresAtInThePast_Returns400ExpiryNotAfterSharedAt()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_past_expiry");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_past_expiry_recipient");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email, DateTime.UtcNow - OneDay);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ExpiryNotAfterSharedAtCode, ExpiryNotAfterSharedAtMessage);
        Assert.Empty(await StoredSharesAsync(factory, scenario.ItemId));
    }

    // --- AC8: request validation ---

    [Fact]
    public async Task ShareDataItem_RecipientEmailMissing_Returns400ValidationError()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_no_email");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipientEmail: null);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ValidationCode, ValidationMessage);
    }

    [Fact]
    public async Task ShareDataItem_RecipientEmailBlank_Returns400ValidationError()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_blank_email");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, "   ");

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ValidationCode, ValidationMessage);
    }

    [Fact]
    public async Task ShareDataItem_RecipientEmailNotAnEmail_Returns400ValidationError()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_bad_email");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, InvalidEmail);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ValidationCode, ValidationMessage);
    }

    [Fact]
    public async Task ShareDataItem_RecipientEmailLongerThanTheMaximum_Returns400ValidationError()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_long_email");
        var tooLong = new string('a', MaxEmailLength + 1 - EmailDomain.Length) + EmailDomain;

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, tooLong);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ValidationCode, ValidationMessage);
    }

    // --- AC9: authentication ---

    [Fact]
    public async Task ShareDataItem_Anonymous_Returns401()
    {
        var response = await PostShareAsync(factory.CreateClient(), Guid.NewGuid(), Email("share_anonymous_recipient"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- AC10a: the order of the checks when several fail at once ---

    [Fact]
    public async Task ShareDataItem_InvalidRequestOnAMissingItem_Returns400ValidationErrorFirst()
    {
        var (caller, _) = await MembershipSetup.CreateUserAsync(factory, "share_order_validation");

        var response = await PostShareAsync(caller, Guid.NewGuid(), InvalidEmail);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ValidationCode, ValidationMessage);
    }

    [Fact]
    public async Task ShareDataItem_NotOwnerUnknownRecipientAndPastExpiry_Returns404First()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_order_owner");
        var (intruder, _) = await MembershipSetup.CreateUserAsync(factory, "share_order_owner_intruder");

        var response = await PostShareAsync(intruder, scenario.ItemId, Email("share_order_owner_nobody"), DateTime.UtcNow - OneDay);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.NotFound, DataItemNotFoundCode, DataItemNotFoundMessage);
    }

    [Fact]
    public async Task ShareDataItem_UnknownRecipientAndPastExpiry_Returns400InvalidRecipientFirst()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_order_recipient");

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, Email("share_order_recipient_nobody"), DateTime.UtcNow - OneDay);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, InvalidRecipientCode, InvalidRecipientMessage);
    }

    [Fact]
    public async Task ShareDataItem_PastExpiryAndAlreadyShared_Returns400ExpiryNotAfterSharedAtFirst()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_order_expiry");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_order_expiry_recipient");
        await ShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email, DateTime.UtcNow - OneDay);

        await ErrorAssert.HasErrorAsync(response, HttpStatusCode.BadRequest, ExpiryNotAfterSharedAtCode, ExpiryNotAfterSharedAtMessage);
    }

    // --- AC10b: expiresAt is read as UTC ---

    [Fact]
    public async Task ShareDataItem_ExpiresAtWithOffset_IsStoredConvertedToUtc()
    {
        var expiresAt = await ShareWithRawExpiryAsync("share_offset", ExpiryWithOffset);

        Assert.Equal(ExpiryWithOffsetAsUtc, expiresAt);
    }

    [Fact]
    public async Task ShareDataItem_ExpiresAtInUtc_IsStoredAsGiven()
    {
        var expiresAt = await ShareWithRawExpiryAsync("share_utc", ExpiryInUtc);

        Assert.Equal(ExpiryAsWritten, expiresAt);
    }

    [Fact]
    public async Task ShareDataItem_ExpiresAtWithoutOffset_IsTakenAsUtc()
    {
        var expiresAt = await ShareWithRawExpiryAsync("share_no_offset", ExpiryWithoutOffset);

        Assert.Equal(ExpiryAsWritten, expiresAt);
    }

    // --- AC10: audited, with the data item as target and the organization of a classified item ---

    [Fact]
    public async Task ShareDataItem_Classified_RecordsTheActorTargetAndPolicyOrganization()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_audit_classified");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_audit_classified_recipient", SecretPriority);

        var records = await AuditRecordsAddedByAsync(factory, () => PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, SucceededOutcome, null, scenario.ItemId);
        Assert.Equal(scenario.OrganizationId, record.OrganizationId);
    }

    [Fact]
    public async Task ShareDataItem_Personal_RecordsTheTargetWithoutOrganization()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_audit_personal");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_audit_personal_recipient");

        var records = await AuditRecordsAddedByAsync(factory, () => PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, SucceededOutcome, null, scenario.ItemId);
        Assert.Null(record.OrganizationId);
    }

    // ADR-0031 point 4: a refused share is audited like every other failed command, without the email
    [Fact]
    public async Task ShareDataItem_RefusedRecipient_RecordsRejectedWithTheTargetAndWithoutTheEmail()
    {
        var scenario = await CreateClassifiedItemAsync(factory, "share_audit_refused");
        var email = Email("share_audit_refused_nobody");

        var records = await AuditRecordsAddedByAsync(factory, () => PostShareAsync(scenario.Owner, scenario.ItemId, email));

        var record = Assert.Single(records);
        AssertRecord(record, scenario.OwnerId, RejectedOutcome, InvalidRecipientCode, scenario.ItemId);
        Assert.Equal(scenario.OrganizationId, record.OrganizationId);
        string?[] texts = [record.Action, record.TargetType, record.Outcome, record.ErrorCode];
        Assert.All(texts, text => Assert.DoesNotContain(email, text ?? string.Empty, StringComparison.OrdinalIgnoreCase));
    }

    // --- helpers ---

    private async Task<DateTime?> ShareWithRawExpiryAsync(string prefix, string rawExpiresAt)
    {
        var scenario = await CreatePersonalItemAsync(factory, prefix);
        var recipient = await CreateRecipientAsync(factory, scenario, $"{prefix}_recipient");
        var json = $$"""{ "recipientEmail": "{{recipient.Email}}", "expiresAt": "{{rawExpiresAt}}" }""";

        var response = await scenario.Owner.PostAsync(
            SharesEndpoint(scenario.ItemId), new StringContent(json, Encoding.UTF8, MediaTypeJson));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.Single(await StoredSharesAsync(factory, scenario.ItemId)).ExpiresAt;
    }

    private static void AssertRecord(DbAuditRecord record, Guid actorUserId, string outcome, string? errorCode, Guid itemId) =>
        Assert.Equal(
            (ShareDataItemAction, (Guid?)actorUserId, outcome, errorCode, (string?)AuditTargetTypes.DataItem, (Guid?)itemId),
            (record.Action, record.ActorUserId, record.Outcome, record.ErrorCode, record.TargetType, record.TargetId));
}
