using DataTrustHub.Domain.ReadModels.Shares;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Features.Tests.Infrastructure.Helpers;
using DataTrustHub.Infrastructure;
using DataTrustHub.Infrastructure.Persistance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ReadRuleScenario;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #3 (ADR-0015) on SQL Server itself (the read rule scenario in a throwaway LocalDB database built by the migrations;
// skipped where LocalDB is missing): the share read side keeps only active shares (S5) at the clock's now, and Shared
// with me applies the read rule (D3''): a deleted item, or a classified one without a clearance at its level, is left out
public sealed class ShareQueriesSqlServerTests(SqlServerReadRuleScenario scenario)
    : IClassFixture<SqlServerReadRuleScenario>
{
    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);

    // --- Shared with me (AC1, AC2, AC3) ---

    // Left out: revoked, expired, expiring exactly now, the deleted item, Apollo Secret (no clearance), and the share
    // received by InternalReader. The item shared again after a revocation is listed once
    [LocalDbFact]
    public async Task ListSharedWith_Recipient_ListsOnlyActiveSharesOfReadableItems()
    {
        var names = await SharedWithNamesAsync(ShareRecipient, Now);

        Assert.Equal(new[] { SharedWithoutExpiry, SharedUntilLater, SharedRevokedThenAgain }.Order(), names.Order());
    }

    // Internal on Apollo is below the Secret item: only the personal item shared with them is listed
    [LocalDbFact]
    public async Task ListSharedWith_ClearanceBelowTheItemsLevel_DoesNotListTheShare()
    {
        Assert.Equal([SharedWithInternalReader], await SharedWithNamesAsync(InternalReader, Now));
    }

    [LocalDbFact]
    public async Task ListSharedWith_ClearanceAtTheItemsLevel_ListsTheShare()
    {
        Assert.Equal([SharedApolloSecret], await SharedWithNamesAsync(ApolloSecretReader, Now));
    }

    // ExpiresAt == now is expired (above); one tick earlier the share is still active
    [LocalDbFact]
    public async Task ListSharedWith_ClockOneTickBeforeExpiry_ListsTheShare()
    {
        Assert.Contains(SharedExpiringNow, await SharedWithNamesAsync(ShareRecipient, Now - OneTick));
    }

    // --- An item's shares (AC6) ---

    [LocalDbFact]
    public async Task ListActiveForDataItem_RevokedThenSharedAgain_ListsOnlyTheActiveShare()
    {
        var entries = await ActiveForDataItemAsync(SharedRevokedThenAgain, Now);

        var active = scenario.AllShares.Single(share =>
            share.DataItemId == scenario.DataItems[SharedRevokedThenAgain].Id && share.RevokedAt is null);
        Assert.Equal(active.Id, Assert.Single(entries).ShareId);
    }

    [LocalDbFact]
    public async Task ListActiveForDataItem_ShareExpiredBeforeNow_IsNotListed()
    {
        Assert.Empty(await ActiveForDataItemAsync(SharedExpired, Now));
    }

    [LocalDbFact]
    public async Task ListActiveForDataItem_ShareExpiringExactlyAtNow_IsNotListed()
    {
        Assert.Empty(await ActiveForDataItemAsync(SharedExpiringNow, Now));
    }

    // --- helpers ---

    private Task<List<string>> SharedWithNamesAsync(string userKey, DateTime now) =>
        WithQueriesAsync(now, async queries =>
            (await queries.ListSharedWithAsync(scenario.Users[userKey].Id, CancellationToken.None)).Select(entry => entry.Name).ToList());

    private Task<IReadOnlyList<DataItemShareEntry>> ActiveForDataItemAsync(string itemKey, DateTime now) =>
        WithQueriesAsync(now, queries => queries.ListActiveForDataItemAsync(scenario.DataItems[itemKey].Id, CancellationToken.None));

    // The production read-side registrations over the scenario's database, with a TestClock at now registered
    // before them, so the adapter gets the clock from DI as the host's would
    private async Task<TResult> WithQueriesAsync<TResult>(DateTime now, Func<IShareQueries, Task<TResult>> read)
    {
        await using var db = scenario.CreateContext();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new TestClock(new DateTimeOffset(now)));
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        services.AddSingleton<DContext>(db);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        return await read(scope.ServiceProvider.GetRequiredService<IShareQueries>());
    }
}
