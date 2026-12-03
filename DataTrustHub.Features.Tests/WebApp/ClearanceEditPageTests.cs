using System.Globalization;
using System.Net;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;
using static DataTrustHub.Features.Tests.WebApp.Helpers.WebAppPages;

namespace DataTrustHub.Features.Tests.WebApp;

// #190: an organization admin changes a clearance's name and classification level from the clearances list;
// its user and policy never change (ADR-0029)
public class ClearanceEditPageTests : IClassFixture<StubbedApiWebAppFactory>
{
    private const string OrganizationName = "Acme Research";
    private const string PolicyName = "Project Apollo";
    private const string GranteeEmail = "grantee@datatrusthub.test";
    private const string NewName = "Secret on Apollo";
    private const string TooLongMessage = "The name must be at most 256 characters.";
    private const string UserIdInput = "UserId";
    private const string PolicyIdInput = "PolicyId";
    private const string UserIdField = "userId";
    private const string PolicyIdField = "policyId";

    // Two of the standard classification levels: the current one and the one picked on the form
    private const string CurrentLevelName = "Internal";
    private const int CurrentLevelPriority = 1;
    private const string NewLevelName = "Secret";
    private const int NewLevelPriority = 3;

    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();
    private static readonly Guid GranteeId = Guid.NewGuid();

    private static readonly EditedClearance Clearance = new(
        Guid.NewGuid(), "Internal on Apollo", GranteeId, PolicyId, CurrentLevelName, CurrentLevelPriority);

    private readonly StubbedApiWebAppFactory factory;
    private readonly HttpClient client;

    public ClearanceEditPageTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        factory.Api.Answer(HttpMethod.Get, ApiMembers(OrganizationId), HttpStatusCode.OK, MembersBody(GranteeId, GranteeEmail));
        factory.Api.Answer(HttpMethod.Get, ApiPolicies(OrganizationId), HttpStatusCode.OK,
            PoliciesBody(PolicyId, PolicyName, OrganizationId));
        factory.Api.Answer(HttpMethod.Get, ApiClearances(OrganizationId), HttpStatusCode.OK, ClearancesBody(Clearance));
        factory.Api.Answer(HttpMethod.Get, ApiClearance(OrganizationId, Clearance.Id), HttpStatusCode.OK,
            ClearanceBody(Clearance));
        AnswerMyRole(OrgAdminRole);
        client = CreateClient(factory);
    }

    private static string EditPath => EditClearancePath(OrganizationId, Clearance.Id);

    private static string ApiPath => ApiClearance(OrganizationId, Clearance.Id);

    // AC3
    [Fact]
    public async Task ClearancesList_OrganizationAdmin_HasEditLinkPerClearance()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, ClearancesPath(OrganizationId));

        Assert.Contains($"href=\"{EditPath}\"", page);
    }

    // AC3
    [Fact]
    public async Task EditForm_OrganizationAdmin_IsPrefilledWithTheCurrentNameAndLevel()
    {
        var page = await OpenFormAsync();

        Assert.Equal(Clearance.Name, InputValueOf(page, NameInput));
        Assert.Equal(Priority(CurrentLevelPriority), SelectedOptionOf(page, LevelInput));
    }

    // AC3: the user and the policy are shown, by email and name
    [Fact]
    public async Task EditForm_OrganizationAdmin_ShowsTheClearancesUserAndPolicy()
    {
        var page = await OpenFormAsync();

        Assert.Contains(GranteeEmail, page);
        Assert.Contains(PolicyName, page);
    }

    // AC3: the user and the policy are read-only, so the form has no field for them
    [Fact]
    public async Task EditForm_OrganizationAdmin_HasNoFieldForTheUserOrPolicy()
    {
        var page = await OpenFormAsync();

        var form = Assert.Single(FormsOf(page), form => IsPostTo(form.Tag, EditPath));
        Assert.False(HasFormField(form.Inner, UserIdInput));
        Assert.False(HasFormField(form.Inner, PolicyIdInput));
    }

    // AC3: the level is picked from the same options as on the Grant form
    [Fact]
    public async Task EditForm_OrganizationAdmin_OffersTheSameLevelsAsTheGrantForm()
    {
        var edit = await OpenFormAsync();
        var grant = await GetPageAsync(client, GrantClearancePath(OrganizationId));

        Assert.Equal(OptionsOf(grant, LevelInput), OptionsOf(edit, LevelInput));
    }

    // AC3 and AC6: the form posts back to the edit route with an antiforgery token
    [Fact]
    public async Task EditForm_OrganizationAdmin_PostsToTheEditRouteWithAntiforgeryToken()
    {
        var page = await OpenFormAsync();

        var form = Assert.Single(FormsOf(page), form => IsPostTo(form.Tag, EditPath));
        Assert.Contains($"name=\"{AntiforgeryField}\"", form.Inner);
    }

    // AC3
    [Fact]
    public async Task Save_Success_CallsTheUpdateEndpointWithTheNameAndLevel()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.NoContent);

        await SaveAsync(NewName, NewLevelPriority);

        var request = Assert.Single(factory.Api.Requests,
            request => request.Method == HttpMethod.Put.Method && request.Path == ApiPath);
        Assert.Equal(NewName, FieldOf(request.Body, NameField)?.GetString());
        Assert.Equal(NewLevelName, FieldOf(request.Body, LevelNameField)?.GetString());
        Assert.Equal(NewLevelPriority, FieldOf(request.Body, LevelPriorityField)?.GetInt32());
    }

    // AC3: the user and the policy of a clearance never change, so they are not sent
    [Fact]
    public async Task Save_Success_DoesNotSendTheUserOrPolicy()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.NoContent);

        await SaveAsync(NewName, NewLevelPriority);

        var request = Assert.Single(factory.Api.Requests,
            request => request.Method == HttpMethod.Put.Method && request.Path == ApiPath);
        Assert.False(HasField(request.Body, UserIdField));
        Assert.False(HasField(request.Body, PolicyIdField));
    }

    // AC3
    [Fact]
    public async Task Save_Success_RedirectsToTheClearancesListWithSuccessMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.NoContent);

        var response = await SaveAsync(NewName, NewLevelPriority);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ClearancesPath(OrganizationId), response.Headers.Location!.OriginalString);
        Assert.True(HasSuccessAlert(await FollowAsync(client, response)));
    }

    // AC4: one's own clearance (C8) is refused on the form, with the entered name and level kept
    [Fact]
    public async Task Save_OwnClearance_ShowsTheConflictOnTheFormWithTheEnteredValues()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.Conflict,
            ErrorBody(CannotChangeOwnCode, CannotChangeOwnDescription));

        var response = await SaveAsync(NewName, NewLevelPriority);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(CannotChangeOwnDescription, page);
        Assert.Equal(NewName, InputValueOf(page, NameInput));
        Assert.Equal(Priority(NewLevelPriority), SelectedOptionOf(page, LevelInput));
    }

    // AC4: the form shown after the refusal still names the clearance's user and policy
    [Fact]
    public async Task Save_OwnClearance_StillShowsTheUserAndPolicy()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.Conflict,
            ErrorBody(CannotChangeOwnCode, CannotChangeOwnDescription));

        var response = await SaveAsync(NewName, NewLevelPriority);

        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(GranteeEmail, page);
        Assert.Contains(PolicyName, page);
    }

    // AC5
    [Fact]
    public async Task Save_ValidationFailure_ShowsTheValidationMessagesOnTheForm()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.BadRequest, ValidationBody(TooLongMessage));

        var response = await SaveAsync(NewName, NewLevelPriority);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(TooLongMessage, page);
        Assert.Equal(NewName, InputValueOf(page, NameInput));
    }

    // AC5
    [Fact]
    public async Task Save_NotFound_RedirectsToTheClearancesListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPath, HttpStatusCode.NotFound,
            ErrorBody(ClearanceNotFoundCode, ClearanceNotFoundDescription));

        var response = await SaveAsync(NewName, NewLevelPriority);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ClearancesPath(OrganizationId), response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasErrorAlert(page, ClearanceNotFoundDescription));
        Assert.False(HasSuccessAlert(page));
    }

    // AC5: a clearance that no longer exists does not open the form
    [Fact]
    public async Task EditForm_NotFound_RedirectsToTheClearancesListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Get, ApiPath, HttpStatusCode.NotFound,
            ErrorBody(ClearanceNotFoundCode, ClearanceNotFoundDescription));
        await SignInAsync(factory, client, UserRole);

        var response = await client.GetAsync(EditPath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ClearancesPath(OrganizationId), response.Headers.Location!.OriginalString);
        Assert.True(HasErrorAlert(await FollowAsync(client, response), ClearanceNotFoundDescription));
    }

    // AC6
    [Fact]
    public async Task Save_WithoutAntiforgeryToken_IsRejectedWithoutCallingTheApi()
    {
        await SignInAsync(factory, client, UserRole);

        var response = await client.PostAsync(EditPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [NameInput] = NewName,
            [LevelInput] = Priority(NewLevelPriority)
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(factory.Api.WasCalled(HttpMethod.Put, ApiPath));
    }

    // AC6: a member who is not an organization admin is turned away the same way as from the Grant form
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdmin_IsTurnedAwayLikeTheGrantForm()
    {
        AnswerMyRole(MemberRole);
        await SignInAsync(factory, client, UserRole);

        var grant = await client.GetAsync(GrantClearancePath(OrganizationId));
        var edit = await client.GetAsync(EditPath);

        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal(MyOrganizationsPath, edit.Headers.Location!.OriginalString);
        Assert.Equal(grant.StatusCode, edit.StatusCode);
        Assert.Equal(grant.Headers.Location!.OriginalString, edit.Headers.Location!.OriginalString);
    }

    // AC6: the organization admin check comes first, so a member who is not an organization admin is turned
    // away to My organizations even when the API would answer the clearance's GET with 404
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdminAndClearanceNotFound_IsTurnedAwayToMyOrganizations()
    {
        AnswerMyRole(MemberRole);
        factory.Api.Answer(HttpMethod.Get, ApiPath, HttpStatusCode.NotFound,
            ErrorBody(ClearanceNotFoundCode, ClearanceNotFoundDescription));
        await SignInAsync(factory, client, UserRole);

        var response = await client.GetAsync(EditPath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(MyOrganizationsPath, response.Headers.Location!.OriginalString);
    }

    // AC6: a member who is not an organization admin never gets the clearance read from the API
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdmin_DoesNotReadTheClearance()
    {
        AnswerMyRole(MemberRole);
        await SignInAsync(factory, client, UserRole);

        await client.GetAsync(EditPath);

        Assert.False(factory.Api.WasCalled(HttpMethod.Get, ApiPath));
    }

    // AC6
    [Fact]
    public async Task EditForm_Anonymous_RedirectsToLogin()
    {
        var response = await client.GetAsync(EditPath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location!.AbsolutePath);
    }

    private void AnswerMyRole(string role) =>
        factory.Api.Answer(HttpMethod.Get, ApiMyOrganizations, HttpStatusCode.OK,
            MyOrganizationsBody(OrganizationId, OrganizationName, role));

    private async Task<string> OpenFormAsync()
    {
        await SignInAsync(factory, client, UserRole);
        return await GetPageAsync(client, EditPath);
    }

    private async Task<HttpResponseMessage> SaveAsync(string name, int levelPriority)
    {
        await SignInAsync(factory, client, UserRole);
        return await PostFormAsync(client, EditPath, EditPath, new Dictionary<string, string>
        {
            [NameInput] = name,
            [LevelInput] = Priority(levelPriority)
        });
    }

    private static string Priority(int priority) => priority.ToString(CultureInfo.InvariantCulture);
}
