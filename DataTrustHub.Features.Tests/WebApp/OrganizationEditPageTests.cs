using System.Net;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;
using static DataTrustHub.Features.Tests.WebApp.Helpers.WebAppPages;

namespace DataTrustHub.Features.Tests.WebApp;

// #190: the platform admin renames an organization from the organizations list
public class OrganizationEditPageTests : IClassFixture<StubbedApiWebAppFactory>
{
    private const string CurrentName = "Acme Research";
    private const string NewName = "Acme Labs";
    private const string TooLongMessage = "The name must be at most 256 characters.";

    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly StubbedApiWebAppFactory factory;
    private readonly HttpClient client;

    public OrganizationEditPageTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        factory.Api.Answer(HttpMethod.Get, ApiOrganizations, HttpStatusCode.OK, OrganizationsBody(OrganizationId, CurrentName));
        factory.Api.Answer(HttpMethod.Get, ApiOrganization(OrganizationId), HttpStatusCode.OK,
            OrganizationBody(OrganizationId, CurrentName));
        client = CreateClient(factory);
    }

    // AC1
    [Fact]
    public async Task OrganizationsList_PlatformAdmin_HasEditLinkPerOrganization()
    {
        await SignInAsync(factory, client, AdminRole);

        var page = await GetPageAsync(client, OrganizationsPath);

        Assert.Contains($"href=\"{EditOrganizationPath(OrganizationId)}\"", page);
    }

    // AC1
    [Fact]
    public async Task EditForm_PlatformAdmin_IsPrefilledWithTheCurrentName()
    {
        await SignInAsync(factory, client, AdminRole);

        var page = await GetPageAsync(client, EditOrganizationPath(OrganizationId));

        Assert.Equal(CurrentName, InputValueOf(page, NameInput));
    }

    // AC1 and AC6: the form posts back to the edit route with an antiforgery token
    [Fact]
    public async Task EditForm_PlatformAdmin_PostsToTheEditRouteWithAntiforgeryToken()
    {
        await SignInAsync(factory, client, AdminRole);

        var page = await GetPageAsync(client, EditOrganizationPath(OrganizationId));

        var form = Assert.Single(FormsOf(page), form => IsPostTo(form.Tag, EditOrganizationPath(OrganizationId)));
        Assert.Contains($"name=\"{AntiforgeryField}\"", form.Inner);
    }

    // AC1
    [Fact]
    public async Task Save_Success_CallsTheRenameEndpointWithTheName()
    {
        factory.Api.Answer(HttpMethod.Put, ApiOrganization(OrganizationId), HttpStatusCode.NoContent);

        await SaveAsync(NewName);

        var request = Assert.Single(factory.Api.Requests,
            request => request.Method == HttpMethod.Put.Method && request.Path == ApiOrganization(OrganizationId));
        Assert.Equal(NewName, FieldOf(request.Body, NameField)?.GetString());
    }

    // AC1
    [Fact]
    public async Task Save_Success_RedirectsToTheListWithSuccessMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiOrganization(OrganizationId), HttpStatusCode.NoContent);

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(OrganizationsPath, response.Headers.Location!.OriginalString);
        Assert.True(HasSuccessAlert(await FollowAsync(client, response)));
    }

    // AC4
    [Fact]
    public async Task Save_NameInUse_ShowsTheConflictOnTheFormWithTheEnteredName()
    {
        factory.Api.Answer(HttpMethod.Put, ApiOrganization(OrganizationId), HttpStatusCode.Conflict,
            ErrorBody(OrganizationNameInUseCode, OrganizationNameInUseDescription));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(OrganizationNameInUseDescription, page);
        Assert.Equal(NewName, InputValueOf(page, NameInput));
    }

    // AC5
    [Fact]
    public async Task Save_ValidationFailure_ShowsTheValidationMessagesOnTheForm()
    {
        factory.Api.Answer(HttpMethod.Put, ApiOrganization(OrganizationId), HttpStatusCode.BadRequest,
            ValidationBody(TooLongMessage));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(TooLongMessage, page);
        Assert.True(HasFormField(page, NameInput));
    }

    // AC5
    [Fact]
    public async Task Save_NotFound_RedirectsToTheListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Put, ApiOrganization(OrganizationId), HttpStatusCode.NotFound,
            ErrorBody(OrganizationNotFoundCode, OrganizationNotFoundDescription));

        var response = await SaveAsync(NewName);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(OrganizationsPath, response.Headers.Location!.OriginalString);
        var page = await FollowAsync(client, response);
        Assert.True(HasErrorAlert(page, OrganizationNotFoundDescription));
        Assert.False(HasSuccessAlert(page));
    }

    // AC5: an organization that no longer exists does not open the form
    [Fact]
    public async Task EditForm_NotFound_RedirectsToTheListWithErrorMessage()
    {
        factory.Api.Answer(HttpMethod.Get, ApiOrganization(OrganizationId), HttpStatusCode.NotFound,
            ErrorBody(OrganizationNotFoundCode, OrganizationNotFoundDescription));
        await SignInAsync(factory, client, AdminRole);

        var response = await client.GetAsync(EditOrganizationPath(OrganizationId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(OrganizationsPath, response.Headers.Location!.OriginalString);
        Assert.True(HasErrorAlert(await FollowAsync(client, response), OrganizationNotFoundDescription));
    }

    // AC6
    [Fact]
    public async Task Save_WithoutAntiforgeryToken_IsRejectedWithoutCallingTheApi()
    {
        await SignInAsync(factory, client, AdminRole);

        var response = await client.PostAsync(EditOrganizationPath(OrganizationId),
            new FormUrlEncodedContent(new Dictionary<string, string> { [NameInput] = NewName }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(factory.Api.WasCalled(HttpMethod.Put, ApiOrganization(OrganizationId)));
    }

    // AC6: the same refusal as the create action of the page
    [Fact]
    public async Task EditForm_NonAdmin_IsDeniedLikeTheCreateForm()
    {
        await SignInAsync(factory, client, UserRole);

        var create = await client.GetAsync(CreateOrganizationPath);
        var edit = await client.GetAsync(EditOrganizationPath(OrganizationId));

        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal(AccessDeniedPath, edit.Headers.Location!.AbsolutePath);
        Assert.Equal(create.Headers.Location!.AbsolutePath, edit.Headers.Location!.AbsolutePath);
    }

    // AC6
    [Fact]
    public async Task Save_NonAdmin_IsDeniedWithoutCallingTheApi()
    {
        await SignInAsync(factory, client, UserRole);
        var token = AntiforgeryTokenOf(await client.GetStringAsync(HomePath));

        var response = await client.PostAsync(EditOrganizationPath(OrganizationId),
            new FormUrlEncodedContent(new Dictionary<string, string> { [NameInput] = NewName, [AntiforgeryField] = token }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(AccessDeniedPath, response.Headers.Location!.AbsolutePath);
        Assert.False(factory.Api.WasCalled(HttpMethod.Put, ApiOrganization(OrganizationId)));
    }

    // AC6
    [Fact]
    public async Task EditForm_Anonymous_RedirectsToLogin()
    {
        var response = await client.GetAsync(EditOrganizationPath(OrganizationId));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location!.AbsolutePath);
    }

    private async Task<HttpResponseMessage> SaveAsync(string name)
    {
        await SignInAsync(factory, client, AdminRole);
        return await PostFormAsync(client, EditOrganizationPath(OrganizationId), EditOrganizationPath(OrganizationId),
            new Dictionary<string, string> { [NameInput] = name });
    }
}
