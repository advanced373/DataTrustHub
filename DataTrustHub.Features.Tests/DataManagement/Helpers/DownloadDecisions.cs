using DataTrustHub.Domain.Auditing;
using DataTrustHub.Domain.ReadModels.DataItems;
using DataTrustHub.Features.DataManagement.GetDataItem;
using DataTrustHub.Features.Tests.Auditing.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.ReadModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static DataTrustHub.Features.Tests.Auditing.Helpers.DataAccessAuditSetup;
using static DataTrustHub.Features.Tests.DataManagement.Helpers.ReadRuleScenario;

namespace DataTrustHub.Features.Tests.DataManagement.Helpers;

// #216: the whole download decision (the access attributes read in SQL, then the decision) on a ReadRuleScenario,
// whatever database holds its rows, with the clock at the scenario's Now
public static class DownloadDecisions
{
    private const string ContentColumn = "Content";

    // User, data item, and the denial reason recorded; null when the download is permitted
    public static TheoryData<string, string, string?> Cases => new()
    {
        { Owner, OwnerPersonal, null },
        { ShareRecipient, SharedWithoutExpiry, null },
        { ShareRecipient, SharedUntilLater, null },
        { ShareRecipient, SharedRevokedThenAgain, null },
        { ApolloSecretReader, ApolloSecret, null },
        { ApolloSecretReader, ApolloConfidential, null },
        { Owner, OwnerPersonalDeleted, ItemDeletedCode },
        { ShareRecipient, SharedDeleted, ItemDeletedCode },
        { UnclearedUser, OwnerPersonalDeleted, ItemDeletedCode },
        { ApolloSecretReader, ApolloSecretDeleted, ItemDeletedCode },
        { InternalReader, ApolloSecretDeleted, ItemDeletedCode },
        { UnclearedUser, ApolloSecretDeleted, ItemDeletedCode },
        { UnclearedUser, ApolloPublic, NoClearanceCode },
        { Admin, ApolloPublic, NoClearanceCode },
        { HrTopSecretReader, ApolloPublic, NoClearanceCode },
        { RevokedOwner, RevokedOwnerApolloConfidential, NoClearanceCode },
        { ShareRecipient, SharedApolloSecret, NoClearanceCode },
        { InternalReader, ApolloConfidential, LevelTooLowCode },
        { DemotedOwner, DemotedOwnerApolloConfidential, LevelTooLowCode },
        { InternalReader, SharedApolloSecret, LevelTooLowCode },
        { ApolloSecretReader, OwnerPersonal, NotOwnerOrRecipientCode },
        { Admin, OwnerPersonal, NotOwnerOrRecipientCode },
        { ShareRecipient, SharedRevoked, NotOwnerOrRecipientCode },
        { ShareRecipient, SharedExpired, NotOwnerOrRecipientCode },
        { ShareRecipient, SharedExpiringNow, NotOwnerOrRecipientCode },
        { ShareRecipient, SharedWithInternalReader, NotOwnerOrRecipientCode }
    };

    internal static async Task AssertCaseAsync(ReadRuleScenario scenario, string userKey, string itemKey, string? reason)
    {
        var download = await DownloadAsync(scenario, userKey, itemKey);

        var expectedOutcome = reason is null ? AuditOutcome.Succeeded : AuditOutcome.Denied;
        Assert.Equal(
            (reason is null, expectedOutcome, reason),
            (download.IsPermitted, download.Record.Outcome, download.Record.ErrorCode));
    }

    // The download permits exactly what the SQL form shows, and each refusal has one of the four reasons: the
    // "not found" code would mean the decision permitted what the SQL form hides
    internal static async Task AssertEveryPairAgreesWithTheSqlFormAsync(ReadRuleScenario scenario)
    {
        var mismatches = new List<string>();
        foreach (var userKey in scenario.Users.Keys)
        {
            var visibleIds = await VisibleIdsAsync(scenario, userKey);
            foreach (var (itemKey, item) in scenario.DataItems)
            {
                var download = await DownloadAsync(scenario, userKey, itemKey);
                var visible = visibleIds.Contains(item.Id);
                if (!Agrees(download, visible))
                    mismatches.Add($"user '{userKey}', data item '{itemKey}': in VisibleTo = {visible}, "
                        + $"permitted = {download.IsPermitted}, code = {download.Record.ErrorCode}");
            }
        }

        Assert.True(mismatches.Count == 0,
            "The download and the SQL form of the read rule disagree:" + Environment.NewLine
            + string.Join(Environment.NewLine, mismatches));
    }

    // AC5 in the SQL itself: no command of a denied read names the content column. The permitted download shows
    // that the captured commands would reveal it, and that it is read after the attributes only
    internal static async Task AssertContentIsReadOnlyAfterAPermitAsync(ReadRuleScenario scenario)
    {
        var denied = await DownloadAsync(scenario, UnclearedUser, ApolloSecret);
        var permitted = await DownloadAsync(scenario, ApolloSecretReader, ApolloSecret);

        Assert.NotEmpty(denied.Commands);
        Assert.DoesNotContain(denied.Commands, NamesContent);
        Assert.False(NamesContent(permitted.Commands[0]));
        Assert.Contains(permitted.Commands.Skip(1), NamesContent);
    }

    private static bool Agrees(DownloadOutcome download, bool visible) =>
        visible
            ? download.IsPermitted && download.Record.ErrorCode is null
            : !download.IsPermitted && DenialReasonCodes.Contains(download.Record.ErrorCode);

    private static bool NamesContent(string command) => command.Contains(ContentColumn, StringComparison.Ordinal);

    private static async Task<DownloadOutcome> DownloadAsync(ReadRuleScenario scenario, string userKey, string itemKey)
    {
        var commands = new List<string>();
        await using var source = scenario.CreateContext();
        await using var db = WithCapturedCommands(source, commands);
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new TestClock(new DateTimeOffset(Now)));
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        services.AddSingleton<DContext>(db);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var auditLog = new FakeAuditLog();
        var handler = new GetDataItemHandler(
            scope.ServiceProvider.GetRequiredService<IDataItemQueries>(), auditLog, NullLogger<GetDataItemHandler>.Instance);

        var result = await handler.Handle(
            new GetDataItemQuery(scenario.DataItems[itemKey].Id, scenario.Users[userKey].Id), CancellationToken.None);

        return new DownloadOutcome(result.IsSuccess, Assert.Single(auditLog.Appended), commands);
    }

    // The scenario's own connection and provider, with the text of every executed command kept
    private static DContext WithCapturedCommands(DContext source, List<string> commands)
    {
        var options = new DbContextOptionsBuilder<DContext>()
            .LogTo(commands.Add, [RelationalEventId.CommandExecuted], LogLevel.Information);
        var connection = source.Database.GetDbConnection();
        if (source.Database.IsSqlite()) options.UseSqlite(connection);
        else options.UseSqlServer(connection);
        return new DContext(options.Options);
    }

    private static async Task<HashSet<Guid>> VisibleIdsAsync(ReadRuleScenario scenario, string userKey)
    {
        await using var db = scenario.CreateContext();
        var visibleIds = await db.DataItems.AsNoTracking()
            .VisibleTo(db, scenario.Users[userKey].Id, Now)
            .Select(item => item.Id)
            .ToListAsync();
        return visibleIds.ToHashSet();
    }

    private sealed record DownloadOutcome(bool IsPermitted, AuditRecord Record, List<string> Commands);
}
