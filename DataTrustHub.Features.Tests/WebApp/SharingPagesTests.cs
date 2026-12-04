using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;
using static DataTrustHub.Features.Tests.WebApp.Helpers.WebAppPages;

namespace DataTrustHub.Features.Tests.WebApp;

// #3 step 3: the owner shares a data item and revokes a share; the recipient sees it under Shared with me
public partial class SharingPagesTests : IClassFixture<StubbedApiWebAppFactory>
{
    private const string DataListPath = "/Data";
    private const string SharedWithMePath = "/Data/SharedWithMe";
    private const string ApiDataItems = "data";
    private const string ApiSharedWithMe = "data/shared-with-me";
    private const string RecipientEmailInput = "RecipientEmail";
    private const string ExpiresOnInput = "ExpiresOn";
    private const string RecipientEmailField = "recipientEmail";
    private const string ExpiresAtField = "expiresAt";
    private const string ItemName = "quarterly-report.pdf";
    private const string OtherItemName = "colleague-notes.txt";
    private const string OwnerEmail = "owner@datatrusthub.test";
    private const string RecipientEmail = "recipient@datatrusthub.test";
    private const string SecretMarking = "Secret";
    private const int SecretPriority = 2;
    private const string ExpiryDate = "2027-03-10";
    private const string DayAfterExpiryDate = "2027-03-11";
    private const string SharedAtDate = "2026-11-20";
    private const string NeverExpires = "never";
    private const string InvalidRecipientCode = "Share.InvalidRecipient";
    private const string InvalidRecipientDescription = "The recipient cannot receive this share.";
    private const string AlreadySharedCode = "Share.AlreadyShared";
    private const string AlreadySharedDescription = "The data item is already shared with this user.";
    private const string ShareNotFoundCode = "Share.NotFound";
    private const string ShareNotFoundDescription = "The share was not found.";
    private const string DataItemNotFoundCode = "DataItem.NotFound";
    private const string DataItemNotFoundDescription = "The data item was not found.";
    private const string EmailTooLongMessage = "The recipient email must be at most 256 characters.";
    private const string TryAgainLater = "try again later";
    private const string RecipientAccess = "access";

    private static readonly Guid ItemId = Guid.NewGuid();
    private static readonly Guid OtherItemId = Guid.NewGuid();
    private static readonly Guid ShareId = Guid.NewGuid();
    private static readonly DateTime SharedAt = new(2026, 11, 20, 9, 30, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset EndOfExpiryDay = new(2027, 3, 11, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime EndOfExpiryDayUtc = EndOfExpiryDay.UtcDateTime;

    private readonly StubbedApiWebAppFactory factory;
    private readonly HttpClient client;

    public SharingPagesTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        factory.Api.Answer(HttpMethod.Get, ApiDataItems, HttpStatusCode.OK, DataItemsBody());
        AnswerShares();
        client = CreateClient(factory);
    }

    // AC1
    [Fact]
    public async Task DataList_OwnedAndNotOwnedItems_HasShareActionOnlyOnOwnedItem()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, DataListPath);

        Assert.Contains($"href=\"{SharePath(ItemId)}\"", page);
        Assert.DoesNotContain($"href=\"{SharePath(OtherItemId)}\"", page);
    }

    // AC2 and AC8: the form posts back with an antiforgery token, each share has a Revoke form with one too
    [Fact]
    public async Task SharePage_WithShare_ShowsNameFormAndShareWithRevokeButton()
    {
        AnswerShares(ShareJson(RecipientEmail, null));
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharePath(ItemId));

        Assert.Contains(ItemName, page);
        var shareForm = Assert.Single(FormsOf(page), form => IsPostTo(form.Tag, SharePath(ItemId)));
        Assert.Contains($"name=\"{AntiforgeryField}\"", shareForm.Inner);
        Assert.True(HasFormField(shareForm.Inner, RecipientEmailInput));
        Assert.Matches($"<input[^>]*type=\"date\"[^>]*name=\"{ExpiresOnInput}\"|<input[^>]*name=\"{ExpiresOnInput}\"[^>]*type=\"date\"", shareForm.Inner);
        Assert.Contains(RecipientEmail, page);
        Assert.Contains(SharedAtDate, page);
        Assert.Contains($"name=\"{AntiforgeryField}\"", RevokeFormOf(page).Inner);
    }

    // AC2
    [Fact]
    public async Task SharePage_NoShares_ShowsNotSharedYet()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharePath(ItemId));

        Assert.Contains("not shared", page, StringComparison.OrdinalIgnoreCase);
    }

    // AC2 and AC3: an expiry sent as the next day 00:00 UTC is shown as the chosen day, not the day after
    [Fact]
    public async Task SharePage_ExpiryAtMidnightUtc_ShowsTheChosenDay()
    {
        AnswerShares(ShareJson(RecipientEmail, EndOfExpiryDayUtc));
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharePath(ItemId));

        Assert.Contains(ExpiryDate, page);
        Assert.DoesNotContain(DayAfterExpiryDate, page);
    }

    // AC3: the share expires at the end of the chosen UTC day
    [Fact]
    public async Task Share_WithExpiryDate_SendsRecipientAndNextDayMidnightUtc()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.Created, ShareCreatedBody());

        await ShareAsync(ExpiryDate);

        var body = SingleShareRequest().Body;
        Assert.Equal(RecipientEmail, FieldOf(body, RecipientEmailField)?.GetString());
        Assert.Equal(EndOfExpiryDay, FieldOf(body, ExpiresAtField)?.GetDateTimeOffset());
    }

    // AC3
    [Fact]
    public async Task Share_WithoutExpiryDate_SendsNoExpiry()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.Created, ShareCreatedBody());

        await ShareAsync(string.Empty);

        var expiresAt = FieldOf(SingleShareRequest().Body, ExpiresAtField);
        Assert.True(expiresAt is null || expiresAt.Value.ValueKind == JsonValueKind.Null);
    }

    // AC3
    [Fact]
    public async Task Share_Created_ReloadsSharePageWithSuccessAndTheNewShare()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.Created, ShareCreatedBody());

        var response = await ShareAsync(string.Empty);
        AnswerShares(ShareJson(RecipientEmail, null));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(SharePath(ItemId), response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasSuccessAlert(page));
        Assert.Contains(RecipientEmail, page);
    }

    // AC4: the API's invalid-recipient message is shown as it is, nothing added (ADR-0031)
    [Fact]
    public async Task Share_InvalidRecipient_ShowsOnlyTheApiMessageWithEnteredValues()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.BadRequest,
            ErrorBody(InvalidRecipientCode, InvalidRecipientDescription));

        var page = await RefusedFormAsync(await ShareAsync(ExpiryDate));

        Assert.Equal([InvalidRecipientDescription], ValidationSummaryOf(page));
        Assert.Equal(RecipientEmail, InputValueOf(page, RecipientEmailInput));
        Assert.Equal(ExpiryDate, InputValueOf(page, ExpiresOnInput));
    }

    // AC4
    [Fact]
    public async Task Share_ValidationFailure_ShowsTheValidationMessagesOnTheForm()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.BadRequest,
            ValidationBody(EmailTooLongMessage));

        var page = await RefusedFormAsync(await ShareAsync(string.Empty));

        Assert.Contains(EmailTooLongMessage, page);
    }

    // AC4
    [Fact]
    public async Task Share_AlreadyShared_ShowsTheConflictOnTheFormWithEnteredValues()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.Conflict,
            ErrorBody(AlreadySharedCode, AlreadySharedDescription));

        var page = await RefusedFormAsync(await ShareAsync(ExpiryDate));

        Assert.Contains(AlreadySharedDescription, page);
        Assert.Equal(RecipientEmail, InputValueOf(page, RecipientEmailInput));
        Assert.Equal(ExpiryDate, InputValueOf(page, ExpiresOnInput));
    }

    // AC4
    [Fact]
    public async Task Share_TooManyRequests_ShowsTryAgainLaterOnTheForm()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.TooManyRequests);

        var page = await RefusedFormAsync(await ShareAsync(string.Empty));

        Assert.Contains(ValidationSummaryOf(page), message => message.Contains(TryAgainLater, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(RecipientEmail, InputValueOf(page, RecipientEmailInput));
    }

    // AC6a
    [Fact]
    public async Task Share_NotFound_RedirectsToTheDataListWithError()
    {
        factory.Api.Answer(HttpMethod.Post, ApiShares(ItemId), HttpStatusCode.NotFound,
            ErrorBody(DataItemNotFoundCode, DataItemNotFoundDescription));

        var response = await ShareAsync(string.Empty);

        await AssertBackOnDataListWithErrorAsync(response, DataItemNotFoundDescription);
    }

    // AC5
    [Fact]
    public async Task Revoke_Success_CallsTheApiAndReturnsToSharePageWithSuccess()
    {
        factory.Api.Answer(HttpMethod.Delete, ApiShare(ItemId, ShareId), HttpStatusCode.NoContent);

        var response = await RevokeAsync();

        Assert.True(factory.Api.WasCalled(HttpMethod.Delete, ApiShare(ItemId, ShareId)));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(SharePath(ItemId), response.Headers.Location!.OriginalString);
        Assert.True(HasSuccessAlert(await FollowAsync(client, response)));
    }

    // AC5: under ADR-0015 the recipient may still read a classified item through a clearance,
    // so the success message must not claim that the recipient lost access
    [Fact]
    public async Task Revoke_Success_MessageDoesNotClaimTheRecipientLostAccess()
    {
        factory.Api.Answer(HttpMethod.Delete, ApiShare(ItemId, ShareId), HttpStatusCode.NoContent);

        var page = await FollowAsync(client, await RevokeAsync());

        var message = SuccessAlertOf(page);
        Assert.NotEmpty(message);
        Assert.DoesNotContain(RecipientAccess, message, StringComparison.OrdinalIgnoreCase);
    }

    // AC5
    [Fact]
    public async Task Revoke_NotFound_ReturnsToSharePageWithError()
    {
        factory.Api.Answer(HttpMethod.Delete, ApiShare(ItemId, ShareId), HttpStatusCode.NotFound,
            ErrorBody(ShareNotFoundCode, ShareNotFoundDescription));

        var response = await RevokeAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(SharePath(ItemId), response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasErrorAlert(page, ShareNotFoundDescription));
        Assert.False(HasSuccessAlert(page));
    }

    // AC6
    [Fact]
    public async Task SharePage_NotFound_RedirectsToTheDataListWithError()
    {
        factory.Api.Answer(HttpMethod.Get, ApiShares(ItemId), HttpStatusCode.NotFound,
            ErrorBody(DataItemNotFoundCode, DataItemNotFoundDescription));
        await SignInAsync(factory, client, UserRole);

        var response = await client.GetAsync(SharePath(ItemId));

        await AssertBackOnDataListWithErrorAsync(response, DataItemNotFoundDescription);
    }

    // AC7: the badge is the one the data list shows for the same classification
    [Fact]
    public async Task SharedWithMe_WithItem_ShowsNameBadgeOwnerTimesAndDownload()
    {
        factory.Api.Answer(HttpMethod.Get, ApiSharedWithMe, HttpStatusCode.OK, SharedWithMeBody());
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharedWithMePath);
        var dataList = await GetPageAsync(client, DataListPath);

        Assert.Contains(ItemName, page);
        Assert.Contains(BadgesOf(dataList).First(), BadgesOf(page));
        Assert.Contains(OwnerEmail, page);
        Assert.Contains(SharedAtDate, page);
        Assert.Matches($">\\s*{NeverExpires}\\s*<", page);
        Assert.Contains($"href=\"{DataListPath}/Download/{ItemId}\"", page);
    }

    // AC7: an expiry sent as the next day 00:00 UTC is shown as the chosen day, not the day after
    [Fact]
    public async Task SharedWithMe_ExpiryAtMidnightUtc_ShowsTheChosenDay()
    {
        factory.Api.Answer(HttpMethod.Get, ApiSharedWithMe, HttpStatusCode.OK, SharedWithMeBody(EndOfExpiryDayUtc));
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharedWithMePath);

        Assert.Contains(ExpiryDate, page);
        Assert.DoesNotContain(DayAfterExpiryDate, page);
    }

    // AC7
    [Fact]
    public async Task SharedWithMe_Empty_ShowsNothingSharedText()
    {
        factory.Api.Answer(HttpMethod.Get, ApiSharedWithMe, HttpStatusCode.OK, "[]");
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, SharedWithMePath);

        Assert.Contains("nothing shared with you", page, StringComparison.OrdinalIgnoreCase);
    }

    // AC7
    [Fact]
    public async Task Navigation_SignedIn_LinksToSharedWithMe()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, DataListPath);

        Assert.Contains($"href=\"{SharedWithMePath}\"", page);
    }

    // AC8
    [Theory]
    [InlineData(SharedWithMePath)]
    [InlineData("/Data/{0}/Share")]
    public async Task SharingPage_Anonymous_RedirectsToLogin(string path)
    {
        var response = await client.GetAsync(string.Format(path, ItemId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location!.AbsolutePath);
    }

    // AC8
    [Fact]
    public async Task Share_WithoutAntiforgeryToken_IsRejectedWithoutCallingTheApi()
    {
        await SignInAsync(factory, client, UserRole);

        var response = await client.PostAsync(SharePath(ItemId),
            new FormUrlEncodedContent(new Dictionary<string, string> { [RecipientEmailInput] = RecipientEmail }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(factory.Api.WasCalled(HttpMethod.Post, ApiShares(ItemId)));
    }

    // AC8
    [Fact]
    public async Task Revoke_WithoutAntiforgeryToken_IsRejectedWithoutCallingTheApi()
    {
        AnswerShares(ShareJson(RecipientEmail, null));
        await SignInAsync(factory, client, UserRole);
        var revokePath = ActionOf(RevokeFormOf(await GetPageAsync(client, SharePath(ItemId))).Tag);

        var response = await client.PostAsync(revokePath, new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(factory.Api.WasCalled(HttpMethod.Delete, ApiShare(ItemId, ShareId)));
    }

    private static string SharePath(Guid id) => $"{DataListPath}/{id}/Share";

    private static string ApiShares(Guid id) => $"{ApiDataItems}/{id}/shares";

    private static string ApiShare(Guid id, Guid shareId) => $"{ApiShares(id)}/{shareId}";

    private static string ShareCreatedBody() => JsonSerializer.Serialize(new { shareId = ShareId });

    private static object ShareJson(string recipientEmail, DateTime? expiresAt) =>
        new { shareId = ShareId, recipientEmail, sharedAt = SharedAt, expiresAt };

    private void AnswerShares(params object[] shares) =>
        factory.Api.Answer(HttpMethod.Get, ApiShares(ItemId), HttpStatusCode.OK, JsonSerializer.Serialize(shares));

    // An item the caller owns and one shared with them through a policy, both Secret
    private static string DataItemsBody() => JsonSerializer.Serialize(new[]
    {
        DataItemJson(ItemId, ItemName, null, isOwner: true),
        DataItemJson(OtherItemId, OtherItemName, OwnerEmail, isOwner: false)
    });

    private static object DataItemJson(Guid id, string name, string? ownerEmail, bool isOwner) => new
    {
        id, name, size = 1024L, securityMarking = SecretMarking, classificationPriority = SecretPriority,
        policyId = Guid.NewGuid(), policyName = "Project Apollo", ownerEmail, isOwner, canDelete = isOwner
    };

    private static string SharedWithMeBody(DateTime? expiresAt = null) => JsonSerializer.Serialize(new[]
    {
        new
        {
            shareId = ShareId, dataItemId = ItemId, name = ItemName, size = 1024L, securityMarking = SecretMarking,
            classificationPriority = SecretPriority, policyName = "Project Apollo", ownerEmail = OwnerEmail,
            sharedAt = SharedAt, expiresAt
        }
    });

    private async Task<HttpResponseMessage> ShareAsync(string expiresOn)
    {
        await SignInAsync(factory, client, UserRole);
        var path = SharePath(ItemId);
        return await PostFormAsync(client, path, path, new Dictionary<string, string>
        {
            [RecipientEmailInput] = RecipientEmail,
            [ExpiresOnInput] = expiresOn
        });
    }

    private async Task<HttpResponseMessage> RevokeAsync()
    {
        AnswerShares(ShareJson(RecipientEmail, null));
        await SignInAsync(factory, client, UserRole);
        var page = await GetPageAsync(client, SharePath(ItemId));
        return await PostFormAsync(client, SharePath(ItemId), ActionOf(RevokeFormOf(page).Tag),
            new Dictionary<string, string>());
    }

    private RecordedApiRequest SingleShareRequest() =>
        Assert.Single(factory.Api.Requests,
            request => request.Method == HttpMethod.Post.Method && request.Path == ApiShares(ItemId));

    private static async Task<string> RefusedFormAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.True(HasFormField(page, RecipientEmailInput));
        return page;
    }

    private async Task AssertBackOnDataListWithErrorAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(DataListPath, response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasErrorAlert(page, message));
        Assert.False(HasSuccessAlert(page));
    }

    private static (string Tag, string Inner) RevokeFormOf(string page) =>
        Assert.Single(FormsOf(page), form => form.Inner.Contains("Revoke", StringComparison.Ordinal));

    private static string ActionOf(string formTag) => WebUtility.HtmlDecode(ActionAttribute().Match(formTag).Groups["action"].Value);

    // The messages of the form's validation summary
    private static IReadOnlyList<string> ValidationSummaryOf(string page) =>
        ValidationSummaryItem().Matches(ValidationSummary().Match(page).Value)
            .Select(match => match.Groups["message"].Value.Trim()).ToList();

    // The text of the success alert, empty when the page has none
    private static string SuccessAlertOf(string page) =>
        SuccessAlert().Match(page).Groups["message"].Value.Trim();

    private static IReadOnlyList<string> BadgesOf(string page) =>
        BadgeElement().Matches(page).Select(match => match.Value).ToList();

    [GeneratedRegex("action=\"(?<action>[^\"]+)\"")]
    private static partial Regex ActionAttribute();

    [GeneratedRegex("validation-summary-errors[^>]*>.*?</ul>", RegexOptions.Singleline)]
    private static partial Regex ValidationSummary();

    [GeneratedRegex("<li>(?<message>.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex ValidationSummaryItem();

    [GeneratedRegex("class=\"alert alert-success[^\"]*\"[^>]*>(?<message>[^<]*)<", RegexOptions.Singleline)]
    private static partial Regex SuccessAlert();

    [GeneratedRegex("<span class=\"badge [^\"]*\">[^<]*</span>")]
    private static partial Regex BadgeElement();
}
