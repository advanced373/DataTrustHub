using DataTrustHub.Domain.ReadModels.DataItems;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Features.Tests.Infrastructure.Helpers;
using DataTrustHub.Infrastructure;
using DataTrustHub.Infrastructure.Persistance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ReadRuleScenario;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #3 AC6 on SQL Server itself (the read rule scenario in a throwaway LocalDB database built by the migrations;
// skipped where LocalDB is missing): the data item read side takes its now from the TimeProvider in DI (UTC), so the
// clock alone moves a share past its expiry. The scenario's shares never change; the other share cases are held by
// ReadRuleEquivalenceSqlServerTests and, through HTTP, by SharedDataItemReadTests
public sealed class DataItemQueriesSharesSqlServerTests(SqlServerReadRuleScenario scenario)
    : IClassFixture<SqlServerReadRuleScenario>
{
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);
    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);

    // The clock decides: past the expiry of SharedUntilLater, its share is no longer active
    [LocalDbFact]
    public async Task ListReadable_OnSqlServer_ClockPastExpiry_DropsTheExpiredShare()
    {
        var entries = await ListReadableAsync(ShareRecipient, Now + OneDay);

        Assert.DoesNotContain(SharedUntilLater, entries.Select(entry => entry.Name));
        Assert.Contains(SharedWithoutExpiry, entries.Select(entry => entry.Name));
    }

    // ExpiresAt == now gives no access; one tick earlier it still does
    [LocalDbFact]
    public async Task FindReadable_OnSqlServer_ShareExpiringExactlyAtClockNow_ReturnsNull()
    {
        Assert.Null(await FindReadableAsync(SharedExpiringNow, ShareRecipient, Now));
    }

    [LocalDbFact]
    public async Task FindReadable_OnSqlServer_ClockOneTickBeforeExpiry_ReturnsTheItem()
    {
        var item = await FindReadableAsync(SharedExpiringNow, ShareRecipient, Now - OneTick);

        Assert.NotNull(item);
    }

    // --- helpers ---

    private Task<IReadOnlyList<DataItemListEntry>> ListReadableAsync(string userKey, DateTime now) =>
        WithQueriesAsync(now, queries => queries.ListReadableAsync(scenario.Users[userKey].Id, CancellationToken.None));

    private Task<ReadableDataItem?> FindReadableAsync(string itemKey, string userKey, DateTime now) =>
        WithQueriesAsync(now, queries => queries.FindReadableAsync(
            scenario.DataItems[itemKey].Id, scenario.Users[userKey].Id, CancellationToken.None));

    // The production read-side registrations over the scenario's database, with a TestClock at now registered
    // before them, so the adapter gets the clock from DI as the host's would
    private async Task<TResult> WithQueriesAsync<TResult>(DateTime now, Func<IDataItemQueries, Task<TResult>> read)
    {
        await using var db = scenario.CreateContext();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new TestClock(new DateTimeOffset(now)));
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        services.AddSingleton<DContext>(db);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        return await read(scope.ServiceProvider.GetRequiredService<IDataItemQueries>());
    }
}
