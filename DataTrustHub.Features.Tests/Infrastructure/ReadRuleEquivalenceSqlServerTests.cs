using DataTrustHub.Features.Tests.DataManagement;
using DataTrustHub.Features.Tests.DataManagement.Helpers;
using DataTrustHub.Features.Tests.Infrastructure.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #99 and #3 (ADR-0012, ADR-0015) on SQL Server itself (a throwaway LocalDB database built by the migrations; skipped
// where LocalDB is missing): the entity form of the read rule D3'', DataItem.IsReadableBy, and its SQL form,
// DataAccess.VisibleTo, agree on the shared read rule scenario, shares included: active, revoked, expired (at and
// before now), without expiry, of another item, to another recipient, on a classified item and on a deleted item
public sealed class ReadRuleEquivalenceSqlServerTests(SqlServerReadRuleScenario scenario)
    : IClassFixture<SqlServerReadRuleScenario>
{
    private const string SqlServerProvider = "Microsoft.EntityFrameworkCore.SqlServer";

    [LocalDbFact]
    public void Scenario_SqlForm_RunsOnSqlServer()
    {
        using var db = scenario.CreateContext();

        Assert.Equal(SqlServerProvider, db.Database.ProviderName);
    }

    [LocalDbFact]
    public async Task ReadRule_OnSqlServer_EveryUserAndDataItemPair_EntityFormEqualsSqlForm()
    {
        await ReadRuleForms.AssertEveryPairAgreesAsync(scenario);
    }

    [LocalDbTheory]
    [MemberData(nameof(ReadRuleEquivalenceTests.BranchCases), MemberType = typeof(ReadRuleEquivalenceTests))]
    public async Task ReadRule_OnSqlServer_BranchCase_BothFormsGiveExpectedOutcome(
        string branch, string userKey, string itemKey, bool expected)
    {
        await ReadRuleForms.AssertBranchCaseAsync(scenario, branch, userKey, itemKey, expected);
    }
}
