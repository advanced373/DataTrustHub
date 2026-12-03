using System.Net;
using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.Features.Tests.Infrastructure.Helpers;
using DataTrustHub.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DataTrustHub.Features.Tests.Infrastructure;

// #3 step 2 (ADR-0015) end to end on SQL Server (a LocalDB database built by the migrations; skipped where LocalDB is
// missing): deleting a data item through DELETE /data/{id} revokes its shares, and deleting an account through
// DELETE /admin/accounts/{id} removes every share the user received or gave, each in the same save as the deletion.
// A refused deletion touches no share, and the status codes stay those of the endpoints.
public sealed class EndSharesSqlServerTests(LocalDbApiFactory factory) : IClassFixture<LocalDbApiFactory>
{
    private const string EmailDomain = "@example.com";
    private const string AccountsEndpoint = "/admin/accounts";
    private const string ItemName = "end-shares.txt";
    private const string ItemContent = "YWJj";
    private const long ItemSize = 3;

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    // Well before any test runs, so it cannot be mistaken for the moment of a deletion
    private static readonly DateTime SharedAt = new(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EarlierRevocation = SharedAt + OneDay;

    // --- DeleteDataItem: the item's shares are revoked ---

    // AC1, AC6, AC7
    [LocalDbFact]
    public async Task DeleteDataItem_Owner_Returns204AndRevokesTheItemsActiveSharesAtNow()
    {
        var (owner, ownerId) = await CreateUserAsync();
        var itemId = await SaveItemAsync(ownerId);
        var first = await SaveShareAsync(itemId, Guid.NewGuid(), ownerId);
        var second = await SaveShareAsync(itemId, Guid.NewGuid(), ownerId);

        var before = DateTime.UtcNow;
        var response = await owner.DeleteAsync(ItemEndpoint(itemId));
        var after = DateTime.UtcNow;

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var firstRevokedAt = (await LoadShareAsync(first.Id))!.RevokedAt;
        Assert.NotNull(firstRevokedAt);
        Assert.InRange(firstRevokedAt.Value, before, after);
        Assert.Equal(firstRevokedAt, (await LoadShareAsync(second.Id))!.RevokedAt);
    }

    // AC1, AC7
    [LocalDbFact]
    public async Task DeleteDataItem_ShareAlreadyRevoked_KeepsItsEarlierRevocationTime()
    {
        var (owner, ownerId) = await CreateUserAsync();
        var itemId = await SaveItemAsync(ownerId);
        var revoked = await SaveShareAsync(itemId, Guid.NewGuid(), ownerId, EarlierRevocation);

        var response = await owner.DeleteAsync(ItemEndpoint(itemId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(EarlierRevocation, (await LoadShareAsync(revoked.Id))!.RevokedAt);
    }

    // AC3, AC7
    [LocalDbFact]
    public async Task DeleteDataItem_OtherItemsShares_StayActive()
    {
        var (owner, ownerId) = await CreateUserAsync();
        var itemId = await SaveItemAsync(ownerId);
        var otherItemShare = await SaveShareAsync(await SaveItemAsync(ownerId), Guid.NewGuid(), ownerId);

        var response = await owner.DeleteAsync(ItemEndpoint(itemId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null((await LoadShareAsync(otherItemShare.Id))!.RevokedAt);
    }

    // AC2, AC6, AC7: no right to delete
    [LocalDbFact]
    public async Task DeleteDataItem_NonOwner_Returns404AndRevokesNothing()
    {
        var (_, ownerId) = await CreateUserAsync();
        var (intruder, _) = await CreateUserAsync();
        var itemId = await SaveItemAsync(ownerId);
        var share = await SaveShareAsync(itemId, Guid.NewGuid(), ownerId);

        var response = await intruder.DeleteAsync(ItemEndpoint(itemId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await LoadShareAsync(share.Id))!.RevokedAt);
    }

    // AC2, AC6, AC7: an item already deleted (its share left active on purpose) is not deleted again
    [LocalDbFact]
    public async Task DeleteDataItem_AlreadyDeleted_Returns404AndRevokesNothing()
    {
        var (owner, ownerId) = await CreateUserAsync();
        var itemId = await SaveItemAsync(ownerId, isDeleted: true);
        var share = await SaveShareAsync(itemId, Guid.NewGuid(), ownerId);

        var response = await owner.DeleteAsync(ItemEndpoint(itemId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await LoadShareAsync(share.Id))!.RevokedAt);
    }

    // --- DeleteAccount: the user's shares are removed ---

    // AC4, AC6, AC7
    [LocalDbFact]
    public async Task DeleteAccount_Admin_Returns204AndRemovesSharesReceivedAndGiven()
    {
        var admin = await CreateAdminAsync();
        var (_, userId) = await CreateUserAsync();
        var received = await SaveShareAsync(await SaveItemAsync(Guid.NewGuid()), userId, Guid.NewGuid());
        var given = await SaveShareAsync(await SaveItemAsync(userId), Guid.NewGuid(), userId);

        var response = await admin.DeleteAsync(AccountEndpoint(userId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(await LoadShareAsync(received.Id));
        Assert.Null(await LoadShareAsync(given.Id));
    }

    // AC4, AC7
    [LocalDbFact]
    public async Task DeleteAccount_OtherUsersShares_Stay()
    {
        var admin = await CreateAdminAsync();
        var (_, userId) = await CreateUserAsync();
        var otherUsers = await SaveShareAsync(await SaveItemAsync(Guid.NewGuid()), Guid.NewGuid(), Guid.NewGuid());

        var response = await admin.DeleteAsync(AccountEndpoint(userId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(await LoadShareAsync(otherUsers.Id));
    }

    // AC5, AC6, AC7: CheckCanBeDeletedBy refuses an admin's own account
    [LocalDbFact]
    public async Task DeleteAccount_OwnAccount_Returns409AndRemovesNoShares()
    {
        var email = NewEmail();
        var admin = await TestUsers.CreateClientAsync(factory, email, UserRoles.Admin);
        var adminId = await TestUsers.GetIdAsync(factory, email);
        var received = await SaveShareAsync(await SaveItemAsync(Guid.NewGuid()), adminId, Guid.NewGuid());
        var given = await SaveShareAsync(await SaveItemAsync(adminId), Guid.NewGuid(), adminId);

        var response = await admin.DeleteAsync(AccountEndpoint(adminId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotNull(await LoadShareAsync(received.Id));
        Assert.NotNull(await LoadShareAsync(given.Id));
    }

    // AC5, AC6, AC7: shares that name a user id without an account stay when that account is not found
    [LocalDbFact]
    public async Task DeleteAccount_MissingAccount_Returns404AndRemovesNoShares()
    {
        var admin = await CreateAdminAsync();
        var missingUserId = Guid.NewGuid();
        var share = await SaveShareAsync(await SaveItemAsync(Guid.NewGuid()), missingUserId, Guid.NewGuid());

        var response = await admin.DeleteAsync(AccountEndpoint(missingUserId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotNull(await LoadShareAsync(share.Id));
    }

    // --- helpers ---

    private static string ItemEndpoint(Guid id) => $"/data/{id}";

    private static string AccountEndpoint(Guid id) => $"{AccountsEndpoint}/{id}";

    // The fixture's database is shared by the class, so every user gets an email of their own
    private static string NewEmail() => $"endshares_{Guid.NewGuid():N}{EmailDomain}";

    private async Task<(HttpClient Client, Guid Id)> CreateUserAsync()
    {
        var email = NewEmail();
        var client = await TestUsers.CreateClientAsync(factory, email);
        return (client, await TestUsers.GetIdAsync(factory, email));
    }

    private Task<HttpClient> CreateAdminAsync() => TestUsers.CreateClientAsync(factory, NewEmail(), UserRoles.Admin);

    private async Task<Guid> SaveItemAsync(Guid ownerUserId, bool isDeleted = false)
    {
        var item = DataItem.CreatePersonal(ItemName, ItemSize, ItemContent, ownerUserId);
        if (isDeleted) item.MarkDeleted(ownerUserId, DeletionRights.WithoutOrganization);
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IDataItemRepository>().Add(item);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(default);
        return item.Id;
    }

    // A share without an expiry date; revoked at the given time when one is given
    private async Task<Share> SaveShareAsync(
        Guid dataItemId, Guid recipientUserId, Guid sharedByUserId, DateTime? revokedAt = null)
    {
        var share = Share.Create(dataItemId, recipientUserId, sharedByUserId, SharedAt, expiresAt: null).Value;
        if (revokedAt is DateTime revocation) share.Revoke(revocation);
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IShareRepository>().Add(share);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(default);
        return share;
    }

    private async Task<Share?> LoadShareAsync(Guid shareId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IShareRepository>().GetByIdAsync(shareId, default);
    }
}
