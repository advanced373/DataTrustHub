using DataTrustHub.Features._Shared.Messaging;
using DataTrustHub.Features.DataManagement.GetDataItem;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Model;
using DataTrustHub.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DataTrustHub.Features.Tests.Auditing.Helpers.DataAccessAuditSetup;

namespace DataTrustHub.Features.Tests.Infrastructure.Helpers;

// A personal item and the recipient of its shares; ActiveUntil is the expiry of an active share that has one
internal sealed record SharedItem(Guid ItemId, Guid RecipientId, DateTime ActiveUntil);

// One recipient holding several shares of one personal item, in different states (#216): the download is permitted
// when at least one is active, in whatever order they were given. The rows are written directly, because the use
// case refuses a second active share (S3). Works on any ApiFactory: SQLite or LocalDB
public static class ShareStates
{
    internal const string Expired = "expired";
    internal const string Active = "active";
    internal const string WithoutExpiry = "without expiry";
    internal const string Revoked = "revoked";
    internal const string RevokedWithoutExpiry = "revoked without expiry";

    private const string Separator = ", ";
    private const string ItemName = "several-shares.txt";
    private const string PersonalMarking = "UNCLASSIFIED";
    private const long Size = 6;

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    // The states of the recipient's shares, and whether the download is permitted
    public static TheoryData<string, bool> Cases => new()
    {
        { Active, true },
        { WithoutExpiry, true },
        { Join(Expired, Active), true },
        { Join(Active, Expired), true },
        { Join(Expired, WithoutExpiry), true },
        { Join(WithoutExpiry, Expired), true },
        { Join(Revoked, Active), true },
        { Join(Expired, Revoked, RevokedWithoutExpiry, Active, WithoutExpiry), true },
        { string.Empty, false },
        { Expired, false },
        { Revoked, false },
        { RevokedWithoutExpiry, false },
        { Join(Expired, Revoked, RevokedWithoutExpiry), false }
    };

    internal static async Task<SharedItem> SeedAsync(ApiFactory factory, params string[] states)
    {
        var now = DateTime.UtcNow;
        var ownerId = Guid.NewGuid();
        var shared = new SharedItem(Guid.NewGuid(), Guid.NewGuid(), now + OneDay);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DContext>();
        db.DataItems.Add(new DbDataItem
        {
            Id = shared.ItemId,
            Name = ItemName,
            Size = Size,
            Content = Base64Content,
            OwnerUserId = ownerId,
            SecurityMarking = PersonalMarking,
            IsDeleted = false
        });
        db.Shares.AddRange(states.Select(state => NewShare(state, shared, ownerId, now)));
        await db.SaveChangesAsync();
        return shared;
    }

    // The registered handler, so both queries run on the factory's database. A refusal by the decision records its
    // reason; a refusal by the content query alone (the two disagreeing) would record DataItem.NotFound instead
    internal static async Task AssertDownloadAsync(ApiFactory factory, string states, bool permitted)
    {
        var shared = await SeedAsync(factory, states.Split(Separator, StringSplitOptions.RemoveEmptyEntries));
        using var scope = factory.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetDataItemQuery, Result<GetDataItemResponse>>>();

        var result = await handler.Handle(new GetDataItemQuery(shared.ItemId, shared.RecipientId), CancellationToken.None);

        var record = await scope.ServiceProvider.GetRequiredService<DContext>().AuditRecords.AsNoTracking()
            .SingleAsync(entry => entry.TargetId == shared.ItemId);
        Assert.Equal(permitted, result.IsSuccess);
        AssertRecord(
            record, shared.RecipientId, shared.ItemId, null,
            permitted ? Succeeded : Denied, permitted ? null : NotOwnerOrRecipientCode);
    }

    private static string Join(params string[] states) => string.Join(Separator, states);

    private static DbShare NewShare(string state, SharedItem shared, Guid ownerId, DateTime now) =>
        new()
        {
            Id = Guid.NewGuid(),
            DataItemId = shared.ItemId,
            RecipientUserId = shared.RecipientId,
            SharedByUserId = ownerId,
            SharedAt = now - OneDay * 3,
            ExpiresAt = state switch
            {
                Expired => now - OneDay,
                Active or Revoked => shared.ActiveUntil,
                WithoutExpiry or RevokedWithoutExpiry => null,
                _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
            },
            RevokedAt = state is Revoked or RevokedWithoutExpiry ? now - OneDay * 2 : null
        };
}
