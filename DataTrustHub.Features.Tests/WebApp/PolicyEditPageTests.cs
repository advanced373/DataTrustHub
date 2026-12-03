using System.Net;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;
using static DataTrustHub.Features.Tests.WebApp.Helpers.WebAppPages;

namespace DataTrustHub.Features.Tests.WebApp;

// #190: an organization admin renames a policy of their organization from the policies list
public class PolicyEditPageTests : IClassFixture<StubbedApiWebAppFactory>
{
    private const string OrganizationName = "Acme Research";
    private const string CurrentName = "Project Apollo";
    private const string NewName = "Project Artemis";
    private const string TooLongMessage = "The name must be at most 256 characters.";

    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();

    private readonly StubbedApiWebAppFactory factory;
    private readonly HttpClient client;

    public PolicyEditPageTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        factory.Api.Answer(HttpMethod.Get, ApiPolicies(OrganizationId), HttpStatusCode.OK,
            PoliciesBody(PolicyId, CurrentName, OrganizationId));
        factory.Api.Answer(HttpMethod.Get, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.OK,
            PolicyBody(PolicyId, CurrentName, OrganizationId));
        AnswerMyRole(OrgAdminRole);
        client = CreateClient(factory);
    }

    // AC2
    [Fact]
    public async Task PoliciesList_OrganizationAdmin_HasEditLinkPerPolicy()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, PoliciesPath(OrganizationId));

        Assert.Contains($"href=\"{EditPolicyPath(OrganizationId, PolicyId)}\"", page);
    }

    // AC2
    [Fact]
    public async Task EditForm_OrganizationAdmin_IsPrefilledWithTheCurrentName()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, EditPolicyPath(OrganizationId, PolicyId));

        Assert.Equal(CurrentName, InputValueOf(page, NameInput));
    }

    // AC2 and AC6: the form posts back to the edit route with an antiforgery token
    [Fact]
    public async Task EditForm_OrganizationAdmin_PostsToTheEditRouteWithAntiforgeryToken()
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, EditPolicyPath(OrganizationId, PolicyId));

        var form = Assert.Single(FormsOf(page), form => IsPostTo(form.Tag, EditPolicyPath(OrganizationId, PolicyId)));
        Assert.Contains($"name=\"{AntiforgeryField}\"", form.Inner);
    }

    // AC2
    [Fact]
    public async Task Save_Success_CallsTheRenameEndpointWithTheName()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.NoContent);

        await SaveAsync(NewName);

        var request = Assert.Single(factory.Api.Requests,
            request => request.Method == HttpMethod.Put.Method && request.Path == ApiPolicy(OrganizationId, PolicyId));
        Assert.Equal(NewName, FieldOf(request.Body, NameField)?.GetString());
    }

    // AC2
    [Fact]
    public async Task Save_Success_RedirectsToThePoliciesListWithSuccessMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.NoContent);

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(PoliciesPath(OrganizationId), response.Headers.Location!.OriginalString);
        Assert.True(HasSuccessAlert(await FollowAsync(client, response)));
    }

    // AC4
    [Fact]
    public async Task Save_NameInUse_ShowsTheConflictOnTheFormWithTheEnteredName()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.Conflict,
            ErrorBody(PolicyNameInUseCode, PolicyNameInUseDescription));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(PolicyNameInUseDescription, page);
        Assert.Equal(NewName, InputValueOf(page, NameInput));
    }

    // AC5
    [Fact]
    public async Task Save_ValidationFailure_ShowsTheValidationMessagesOnTheForm()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.BadRequest,
            ValidationBody(TooLongMessage));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(TooLongMessage, page);
        Assert.True(HasFormField(page, NameInput));
    }

    // AC5
    [Fact]
    public async Task Save_NotFound_RedirectsToThePoliciesListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.NotFound,
            ErrorBody(PolicyNotFoundCode, PolicyNotFoundDescription));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(PoliciesPath(OrganizationId), response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasErrorAlert(page, PolicyNotFoundDescription));
        Assert.False(HasSuccessAlert(page));
    }

    // AC5: a policy that no longer exists does not open the form
    [Fact]
    public async Task EditForm_NotFound_RedirectsToThePoliciesListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Get, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.NotFound,
            ErrorBody(PolicyNotFoundCode, PolicyNotFoundDescription));
        await SignInAsync(factory, client, UserRole);

        var response = await client.GetAsync(EditPolicyPath(OrganizationId, PolicyId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(PoliciesPath(OrganizationId), response.Headers.Location!.OriginalString);
        Assert.True(HasErrorAlert(await FollowAsync(client, response), PolicyNotFoundDescription));
    }

    // AC6
    [Fact]
    public async Task Save_WithoutAntiforgeryToken_IsRejectedWithoutCallingTheApi()
    {
        await SignInAsync(factory, client, UserRole);

        var response = await client.PostAsync(EditPolicyPath(OrganizationId, PolicyId),
            new FormUrlEncodedContent(new Dictionary<string, string> { [NameInput] = NewName }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(factory.Api.WasCalled(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId)));
    }

    // AC6: a member who is not an organization admin is turned away the same way as from the create form
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdmin_IsTurnedAwayLikeTheCreateForm()
    {
        AnswerMyRole(MemberRole);
        await SignInAsync(factory, client, UserRole);

        var create = await client.GetAsync(CreatePolicyPath(OrganizationId));
        var edit = await client.GetAsync(EditPolicyPath(OrganizationId, PolicyId));

        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal(MyOrganizationsPath, edit.Headers.Location!.OriginalString);
        Assert.Equal(create.StatusCode, edit.StatusCode);
        Assert.Equal(create.Headers.Location!.OriginalString, edit.Headers.Location!.OriginalString);
    }

    // AC6: the organization admin check comes first, so a member who is not an organization admin is turned
    // away to My organizations even when the API would answer the policy's GET with 404
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdminAndPolicyNotFound_IsTurnedAwayToMyOrganizations()
    {
        AnswerMyRole(MemberRole);
        factory.Api.Answer(HttpMethod.Get, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.NotFound,
            ErrorBody(PolicyNotFoundCode, PolicyNotFoundDescription));
        await SignInAsync(factory, client, UserRole);

        var response = await client.GetAsync(EditPolicyPath(OrganizationId, PolicyId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(MyOrganizationsPath, response.Headers.Location!.OriginalString);
    }

    // AC6: a member who is not an organization admin never gets the policy read from the API
    [Fact]
    public async Task EditForm_MemberNotOrganizationAdmin_DoesNotReadThePolicy()
    {
        AnswerMyRole(MemberRole);
        await SignInAsync(factory, client, UserRole);

        await client.GetAsync(EditPolicyPath(OrganizationId, PolicyId));

        Assert.False(factory.Api.WasCalled(HttpMethod.Get, ApiPolicy(OrganizationId, PolicyId)));
    }

    // AC6
    [Fact]
    public async Task EditForm_Anonymous_RedirectsToLogin()
    {
        var response = await client.GetAsync(EditPolicyPath(OrganizationId, PolicyId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location!.AbsolutePath);
    }

    private void AnswerMyRole(string role) =>
        factory.Api.Answer(HttpMethod.Get, ApiMyOrganizations, HttpStatusCode.OK,
            MyOrganizationsBody(OrganizationId, OrganizationName, role));

    private async Task<HttpResponseMessage> SaveAsync(string name)
    {
        await SignInAsync(factory, client, UserRole);
        var path = EditPolicyPath(OrganizationId, PolicyId);
        return await PostFormAsync(client, path, path, new Dictionary<string, string> { [NameInput] = name });
    }
}
