using DataTrustHub.Features.Tests.DataManagement.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.DataManagement;

// #216 (ADR-0032): the download decides exactly by the read rule D3'' and records why it refused, on the read rule
// scenario in SQLite. DownloadDecisionSqlServerTests runs the same on SQL Server LocalDB
public class DownloadDecisionTests(ReadRuleScenario scenario) : IClassFixture<ReadRuleScenario>
{
    [Theory]
    [MemberData(nameof(DownloadDecisions.Cases), MemberType = typeof(DownloadDecisions))]
    public async Task Download_Case_RecordsTheExpectedReason(string userKey, string itemKey, string? reason)
    {
        await DownloadDecisions.AssertCaseAsync(scenario, userKey, itemKey, reason);
    }

    [Fact]
    public async Task Download_EveryUserAndDataItemPair_AgreesWithTheSqlFormOfTheReadRule()
    {
        await DownloadDecisions.AssertEveryPairAgreesWithTheSqlFormAsync(scenario);
    }

    [Fact]
    public async Task Download_ContentColumn_IsReadOnlyAfterAPermit()
    {
        await DownloadDecisions.AssertContentIsReadOnlyAfterAPermitAsync(scenario);
    }
}
