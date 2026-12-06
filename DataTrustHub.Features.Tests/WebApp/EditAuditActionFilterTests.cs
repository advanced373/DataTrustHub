using System.Net;
using DataTrustHub.Features.Administration.RenameOrganization;
using DataTrustHub.Features.Administration.RenamePolicy;
using DataTrustHub.Features.Administration.UpdateClearance;
using DataTrustHub.Features.Tests.WebApp.Helpers;
using Xunit;
using static DataTrustHub.Features.Tests.WebApp.Helpers.AdminEditSpec;
using static DataTrustHub.Features.Tests.WebApp.Helpers.WebAppPages;

namespace DataTrustHub.Features.Tests.WebApp;

// #190 AC8: the audit trail filters offer the new actions. The audit decorator records a command under its
// type name without the Command suffix, so the expected option values are taken from the command types
public class EditAuditActionFilterTests : IClassFixture<StubbedApiWebAppFactory>
{
    private const string CommandSuffix = "Command";
    private const string OrganizationName = "Acme Research";
    private const string MemberEmail = "member@datatrusthub.test";

    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly StubbedApiWebAppFactory factory;
    private readonly HttpClient client;

    public EditAuditActionFilterTests(StubbedApiWebAppFactory factory)
    {
        this.factory = factory;
        factory.Api.Reset();
        factory.Api.Answer(HttpMethod.Get, ApiAccounts, HttpStatusCode.OK, "[]");
        factory.Api.Answer(HttpMethod.Get, ApiAuditRecords, HttpStatusCode.OK, "[]");
        factory.Api.Answer(HttpMethod.Get, ApiMyOrganizations, HttpStatusCode.OK,
            MyOrganizationsBody(OrganizationId, OrganizationName, OrgAdminRole));
        factory.Api.Answer(HttpMethod.Get, ApiMembers(OrganizationId), HttpStatusCode.OK,
            MembersBody(Guid.NewGuid(), MemberEmail));
        factory.Api.Answer(HttpMethod.Get, ApiOrganizationAuditRecords(OrganizationId), HttpStatusCode.OK, "[]");
        client = CreateClient(factory);
    }

    public static TheoryData<string> OrganizationActions =>
    [
        ActionOf(nameof(RenameOrganizationCommand)),
        ActionOf(nameof(RenamePolicyCommand)),
        ActionOf(nameof(UpdateClearanceCommand))
    ];

    public static TheoryData<string> OrganizationOnlyActions =>
    [
        ActionOf(nameof(RenamePolicyCommand)),
        ActionOf(nameof(UpdateClearanceCommand))
    ];

    // AC8: RenameOrganization is tenant-level, like DeleteOrganization
    [Fact]
    public async Task AuditPage_Admin_ActionFilterOffersRenameOrganization()
    {
        await SignInAsync(factory, client, AdminRole);

        var page = await GetPageAsync(client, AuditPath);

        Assert.Contains(OptionOf(ActionOf(nameof(RenameOrganizationCommand))), page);
    }

    // AC8: a policy or clearance change is not tenant-level, as CreatePolicy is not
    [Theory]
    [MemberData(nameof(OrganizationOnlyActions))]
    public async Task AuditPage_Admin_ActionFilterDoesNotOfferOrganizationOnlyAction(string action)
    {
        await SignInAsync(factory, client, AdminRole);

        var page = await GetPageAsync(client, AuditPath);

        Assert.DoesNotContain(OptionOf(action), page);
    }

    // AC8: the organization audit trail offers the policy rename, the clearance change and the organization
    // rename (recorded with the organization as its target, like DeleteOrganization)
    [Theory]
    [MemberData(nameof(OrganizationActions))]
    public async Task OrganizationAuditPage_OrganizationAdmin_ActionFilterOffersTheAction(string action)
    {
        await SignInAsync(factory, client, UserRole);

        var page = await GetPageAsync(client, OrganizationAuditPath(OrganizationId));

        Assert.Contains(OptionOf(action), page);
    }

    private static string ActionOf(string commandTypeName) => commandTypeName[..^CommandSuffix.Length];

    private static string OptionOf(string action) => $"<option value=\"{action}\">{action}</option>";

    private static string OrganizationAuditPath(Guid organizationId) => $"{MyOrganizationsPath}/{organizationId}/Audit";

    private static string ApiOrganizationAuditRecords(Guid organizationId) => $"organizations/{organizationId}/audit-records";
}
