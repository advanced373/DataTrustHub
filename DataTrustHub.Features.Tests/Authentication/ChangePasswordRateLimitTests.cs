using System.Net;
using DataTrustHub.Features._Shared.RateLimiting;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.Administration.Helpers.AdminSetup;
using static DataTrustHub.Features.Tests.Authentication.Helpers.ChangePasswordSetup;

namespace DataTrustHub.Features.Tests.Authentication;

// #219 AC8: changing a password is limited per caller by the UserLookup policy and spends the same budget as
// find-user-by-email, so an open session cannot guess the current password. Every test uses callers of its own
public class ChangePasswordRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int PermitLimit = 10;
    private const char PathSeparator = '/';

    [Fact]
    public void ChangePasswordEndpoint_RequiresTheUserLookupRateLimitAndAuthorization()
    {
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText!.Trim(PathSeparator) == ChangePasswordEndpoint.Trim(PathSeparator));

        Assert.Equal(RateLimitPolicies.UserLookup, endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
    }

    // After ten wrong guesses even the right current password is refused, and nothing changes
    [Fact]
    public async Task ChangePassword_EleventhCallWithTheRightPassword_Returns429AndChangesNothing()
    {
        const string email = "change_limit_eleventh@example.com";
        var caller = await TestUsers.CreateClientAsync(factory, email);
        var before = await StoredHashAsync(factory, email);
        var guesses = await GuessTimesAsync(caller, PermitLimit);

        var response = await PostChangePasswordAsync(caller, CurrentPassword, NewPassword);

        Assert.All(guesses, status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(before, await StoredHashAsync(factory, email));
    }

    [Fact]
    public async Task ChangePassword_AnotherCallerAfterTheFirstIsLimited_Returns204()
    {
        var first = await TestUsers.CreateClientAsync(factory, "change_limit_first@example.com");
        var second = await TestUsers.CreateClientAsync(factory, "change_limit_second@example.com");
        await GuessTimesAsync(first, PermitLimit + 1);

        var response = await PostChangePasswordAsync(second, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // The budget is the caller's, not the token's: signing in again gives no new guesses
    [Fact]
    public async Task ChangePassword_LimitedCallerWithANewToken_Returns429()
    {
        const string email = "change_limit_new_token@example.com";
        await GuessTimesAsync(await TestUsers.CreateClientAsync(factory, email), PermitLimit);
        var signedInAgain = await TestUsers.CreateClientAsync(factory, email);

        var response = await PostChangePasswordAsync(signedInAgain, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_AfterTenFindUserByEmailCalls_Returns429()
    {
        const string prefix = "change_limit_shared";
        var scenario = await MembershipSetup.CreateOrganizationWithOrgAdminAsync(factory, prefix);
        for (var call = 0; call < PermitLimit; call++)
        {
            var lookup = await PostFindUserByEmailAsync(scenario.OrgAdmin, scenario.OrganizationId, $"{prefix}_orgadmin@example.com");
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        }

        var response = await PostChangePasswordAsync(scenario.OrgAdmin, CurrentPassword, NewPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    private static async Task<List<HttpStatusCode>> GuessTimesAsync(HttpClient caller, int times)
    {
        var statuses = new List<HttpStatusCode>();
        for (var call = 0; call < times; call++)
            statuses.Add((await PostChangePasswordAsync(caller, WrongPassword, NewPassword)).StatusCode);
        return statuses;
    }
}
