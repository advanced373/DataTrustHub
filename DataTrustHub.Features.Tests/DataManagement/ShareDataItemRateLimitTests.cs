using System.Net;
using DataTrustHub.Features._Shared.RateLimiting;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.Administration.Helpers.AdminSetup;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ShareSetup;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0031 point 3, ADR-0025): sharing names the recipient by email, so it is limited by the UserLookup policy
// and spends the same per-caller budget as find-user-by-email (AC9, AC10d). The limiter keeps its state in the app,
// partitioned by caller id: every test uses callers of its own, so no test spends another test's budget
public class ShareDataItemRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int PermitLimit = 10;
    private const string ShareRoutePattern = "data/{id:guid}/shares";
    private const char PathSeparator = '/';

    // --- AC9: the endpoint requires authentication and the UserLookup policy ---

    [Fact]
    public void ShareDataItemEndpoint_RequiresTheUserLookupRateLimitAndAuthorization()
    {
        var endpoint = ShareEndpoints().Single();

        Assert.Equal(RateLimitPolicies.UserLookup, endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
    }

    [Fact]
    public async Task ShareDataItem_EleventhCallOfACaller_Returns429()
    {
        var scenario = await CreatePersonalItemAsync(factory, "share_limit_eleventh");
        var recipient = await CreateRecipientAsync(factory, scenario, "share_limit_eleventh_recipient");
        var statuses = await ShareTimesAsync(scenario.Owner, scenario.ItemId, recipient.Email, PermitLimit);

        var response = await PostShareAsync(scenario.Owner, scenario.ItemId, recipient.Email);

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task ShareDataItem_AnotherCallerAfterTheFirstIsLimited_IsNotLimited()
    {
        var first = await CreatePersonalItemAsync(factory, "share_limit_first");
        var second = await CreatePersonalItemAsync(factory, "share_limit_second");
        var recipient = await CreateRecipientAsync(factory, first, "share_limit_both_recipient");
        await ShareTimesAsync(first.Owner, first.ItemId, recipient.Email, PermitLimit + 1);

        var response = await PostShareAsync(second.Owner, second.ItemId, recipient.Email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ShareDataItem_AnonymousBeyondTheLimit_KeepsReturning401()
    {
        var anonymous = factory.CreateClient();

        var statuses = await ShareTimesAsync(anonymous, Guid.NewGuid(), Email("share_limit_anonymous"), PermitLimit + 1);

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.Unauthorized, status));
    }

    // --- AC10d: sharing and find-user-by-email spend one budget per caller ---

    [Fact]
    public async Task ShareDataItem_AfterTenFindUserByEmailCalls_Returns429()
    {
        var scenario = await MembershipSetup.CreateOrganizationWithOrgAdminAsync(factory, "share_limit_after_lookup");
        var itemId = await UploadAsync(scenario.OrgAdmin, null, null);
        await MembershipSetup.CreateUserAsync(factory, "share_limit_after_lookup_recipient");
        var recipientEmail = Email("share_limit_after_lookup_recipient");
        for (var call = 0; call < PermitLimit; call++)
            Assert.Equal(HttpStatusCode.OK, (await PostFindUserByEmailAsync(scenario.OrgAdmin, scenario.OrganizationId, recipientEmail)).StatusCode);

        var response = await PostShareAsync(scenario.OrgAdmin, itemId, recipientEmail);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task FindUserByEmail_AfterTenShareCalls_Returns429()
    {
        var scenario = await MembershipSetup.CreateOrganizationWithOrgAdminAsync(factory, "share_limit_before_lookup");
        var itemId = await UploadAsync(scenario.OrgAdmin, null, null);
        await MembershipSetup.CreateUserAsync(factory, "share_limit_before_lookup_recipient");
        var recipientEmail = Email("share_limit_before_lookup_recipient");
        var statuses = await ShareTimesAsync(scenario.OrgAdmin, itemId, recipientEmail, PermitLimit);

        var response = await PostFindUserByEmailAsync(scenario.OrgAdmin, scenario.OrganizationId, recipientEmail);

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    // --- helpers ---

    private IEnumerable<RouteEndpoint> ShareEndpoints() =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.Trim(PathSeparator) == ShareRoutePattern)
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(HttpMethods.Post) == true);

    private static async Task<List<HttpStatusCode>> ShareTimesAsync(HttpClient caller, Guid itemId, string recipientEmail, int times)
    {
        var statuses = new List<HttpStatusCode>();
        for (var call = 0; call < times; call++)
            statuses.Add((await PostShareAsync(caller, itemId, recipientEmail)).StatusCode);
        return statuses;
    }
}
