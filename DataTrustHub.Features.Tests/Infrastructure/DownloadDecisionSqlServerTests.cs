using DataTrustHub.Features.Tests.DataManagement.Helpers;
using DataTrustHub.Features.Tests.Infrastructure.Helpers;
using Xunit;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #216 (ADR-0032) on SQL Server itself (skipped where LocalDB is missing): the same cases as DownloadDecisionTests,
// so the query of the access attributes and the decision agree with the SQL form of the read rule there too
public sealed class DownloadDecisionSqlServerTests(SqlServerReadRuleScenario scenario)
    : IClassFixture<SqlServerReadRuleScenario>
{
    [LocalDbTheory]
    [MemberData(nameof(DownloadDecisions.Cases), MemberType = typeof(DownloadDecisions))]
    public async Task Download_OnSqlServer_Case_RecordsTheExpectedReason(string userKey, string itemKey, string? reason)
    {
        await DownloadDecisions.AssertCaseAsync(scenario, userKey, itemKey, reason);
    }

    [LocalDbFact]
    public async Task Download_OnSqlServer_EveryUserAndDataItemPair_AgreesWithTheSqlFormOfTheReadRule()
    {
        await DownloadDecisions.AssertEveryPairAgreesWithTheSqlFormAsync(scenario);
    }

    [LocalDbFact]
    public async Task Download_OnSqlServer_ContentColumn_IsReadOnlyAfterAPermit()
    {
        await DownloadDecisions.AssertContentIsReadOnlyAfterAPermitAsync(scenario);
    }
}
