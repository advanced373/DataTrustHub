extern alias WebApp;

using System.Net;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Microsoft.Extensions.DependencyInjection;
using WebApp::DataTrustHub.Services.Api;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;

namespace DataTrustHub.Features.Tests.WebApp;

// #190 AC5 at the API client: a 404 is flagged as not found and keeps the API's description and its
// individual messages (details), on reads, on 204 writes and through ApiResult.Map
public class EditApiClientTests : IClassFixture<StubbedApiWebAppFactory>, IDisposable
{
    private const string NewName = "Project Artemis";
    private const string FirstDetail = "The policy was removed.";
    private const string SecondDetail = "Ask an organization admin.";
    private const string LevelName = "Secret";
    private const int LevelPriority = 3;

    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();
    private static readonly Guid ClearanceId = Guid.NewGuid();

    private readonly StubbedApiWebAppFactory factory;
    private readonly IServiceScope scope;
    private readonly IAdminApiClient adminApi;

    public EditApiClientTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        scope = factory.Services.CreateScope();
        adminApi = scope.ServiceProvider.GetRequiredService<IAdminApiClient>();
    }

    public void Dispose() => scope.Dispose();

    // A read (GET) answered 404
    [Fact]
    public async Task GetPolicy_NotFoundWithDetails_IsNotFoundAndKeepsTheDetails()
    {
        AnswerNotFound(HttpMethod.Get, ApiPolicy(OrganizationId, PolicyId));

        var result = await adminApi.GetPolicyAsync(OrganizationId, PolicyId, CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // A read (GET) answered 404
    [Fact]
    public async Task GetClearance_NotFoundWithDetails_IsNotFoundAndKeepsTheDetails()
    {
        AnswerNotFound(HttpMethod.Get, ApiClearance(OrganizationId, ClearanceId));

        var result = await adminApi.GetClearanceAsync(OrganizationId, ClearanceId, CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // A write that answers 204 on success (PUT) answered 404
    [Fact]
    public async Task RenamePolicy_NotFoundWithDetails_IsNotFoundAndKeepsTheDetails()
    {
        AnswerNotFound(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId));

        var result = await adminApi.RenamePolicyAsync(OrganizationId, PolicyId, NewName, CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // A write that answers 204 on success (PUT) answered 404
    [Fact]
    public async Task RenameOrganization_NotFoundWithDetails_IsNotFoundAndKeepsTheDetails()
    {
        AnswerNotFound(HttpMethod.Put, ApiOrganization(OrganizationId));

        var result = await adminApi.RenameOrganizationAsync(OrganizationId, NewName, CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // A write that answers 204 on success (PUT) answered 404
    [Fact]
    public async Task UpdateClearance_NotFoundWithDetails_IsNotFoundAndKeepsTheDetails()
    {
        AnswerNotFound(HttpMethod.Put, ApiClearance(OrganizationId, ClearanceId));

        var result = await adminApi.UpdateClearanceAsync(OrganizationId, ClearanceId,
            new ClearanceChange(NewName, LevelName, LevelPriority), CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // Granting reads the new clearance's id through ApiResult.Map, which must carry the 404 over unchanged
    [Fact]
    public async Task GrantClearance_NotFoundWithDetails_IsNotFoundAndKeepsTheDetailsThroughMap()
    {
        AnswerNotFound(HttpMethod.Post, ApiClearances(OrganizationId));

        var result = await adminApi.GrantClearanceAsync(OrganizationId,
            new ClearanceGrant(Guid.NewGuid(), PolicyId, NewName, LevelName, LevelPriority), CancellationToken.None);

        AssertNotFoundWithDetails(result);
    }

    // Only a 404 is flagged as not found: a 409 stays an ordinary refusal, shown on the form (AC4)
    [Fact]
    public async Task RenamePolicy_Conflict_IsNotFlaggedAsNotFound()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.Conflict,
            ErrorBody(PolicyNameInUseCode, PolicyNameInUseDescription));

        var result = await adminApi.RenamePolicyAsync(OrganizationId, PolicyId, NewName, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.False(result.IsNotFound);
        Assert.Equal(PolicyNameInUseDescription, result.ErrorMessage);
    }

    // Only a 404 is flagged as not found: a 400 keeps its validation messages (AC5)
    [Fact]
    public async Task RenamePolicy_ValidationFailure_IsNotFlaggedAsNotFoundAndKeepsTheDetails()
    {
        factory.Api.Answer(HttpMethod.Put, ApiPolicy(OrganizationId, PolicyId), HttpStatusCode.BadRequest,
            ValidationBody(FirstDetail, SecondDetail));

        var result = await adminApi.RenamePolicyAsync(OrganizationId, PolicyId, NewName, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.False(result.IsNotFound);
        Assert.Equal(new[] { FirstDetail, SecondDetail }, result.Details);
    }

    // A 404 body with the description and individual messages, as a ValidationError body carries them
    private void AnswerNotFound(HttpMethod method, string path) =>
        factory.Api.Answer(method, path, HttpStatusCode.NotFound, ValidationBody(FirstDetail, SecondDetail));

    private static void AssertNotFoundWithDetails<T>(ApiResult<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.False(result.IsUnauthorized);
        Assert.True(result.IsNotFound);
        Assert.Equal(ValidationDescription, result.ErrorMessage);
        Assert.Equal(new[] { FirstDetail, SecondDetail }, result.Details);
    }
}
