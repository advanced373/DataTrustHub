using DataTrustHub.Infrastructure.Persistance.ReadModels;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DataTrustHub.Features.Tests.DataManagement.Helpers;

// Both forms of the read rule (D3'') on a ReadRuleScenario, whatever database holds its rows: the entity form,
// DataItem.IsReadableBy, and the SQL form, DataAccess.VisibleTo, both at the scenario's Now
internal static class ReadRuleForms
{
    internal static async Task AssertEveryPairAgreesAsync(ReadRuleScenario scenario)
    {
        var mismatches = new List<string>();

        foreach (var userKey in scenario.Users.Keys)
        {
            var visibleIds = await VisibleIdsAsync(scenario, userKey);
            mismatches.AddRange(scenario.DataItems
                .Select(entry => (
                    ItemKey: entry.Key,
                    Entity: IsReadable(scenario, userKey, entry.Key),
                    Sql: visibleIds.Contains(entry.Value.Id)))
                .Where(pair => pair.Entity != pair.Sql)
                .Select(pair => $"user '{userKey}', data item '{pair.ItemKey}': "
                    + $"IsReadableBy = {pair.Entity}, in VisibleTo = {pair.Sql}"));
        }

        Assert.True(mismatches.Count == 0,
            "The entity form and the SQL form of the read rule disagree:" + Environment.NewLine
            + string.Join(Environment.NewLine, mismatches));
    }

    internal static async Task AssertBranchCaseAsync(
        ReadRuleScenario scenario, string branch, string userKey, string itemKey, bool expected)
    {
        var entityForm = IsReadable(scenario, userKey, itemKey);
        var sqlForm = (await VisibleIdsAsync(scenario, userKey)).Contains(scenario.DataItems[itemKey].Id);

        Assert.True(entityForm == expected && sqlForm == expected,
            $"[{branch}] user '{userKey}', data item '{itemKey}': expected {expected}, "
            + $"IsReadableBy = {entityForm}, in VisibleTo = {sqlForm}");
    }

    // Passes every user's clearances and shares, so the entity form must filter by user and item just as the
    // SQL form does
    private static bool IsReadable(ReadRuleScenario scenario, string userKey, string itemKey) =>
        scenario.DataItems[itemKey].IsReadableBy(
            scenario.Users[userKey].Id, scenario.AllClearances, scenario.AllShares, ReadRuleScenario.Now);

    private static async Task<HashSet<Guid>> VisibleIdsAsync(ReadRuleScenario scenario, string userKey)
    {
        await using var db = scenario.CreateContext();
        var userId = scenario.Users[userKey].Id;

        var visibleIds = await db.DataItems.AsNoTracking()
            .VisibleTo(db, userId, ReadRuleScenario.Now)
            .Select(item => item.Id)
            .ToListAsync();

        return visibleIds.ToHashSet();
    }
}
