using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Organizations;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Model;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DataTrustHub.Features.Tests.DataManagement.Helpers;

// One shared scenario for the read rule (#99), held twice: as domain entities built through the
// factory methods, and as persisted rows with the same ids in an in-memory SQLite database. SQLite
// is relational, so the SQL form of the read rule goes through real SQL translation and NULL semantics.
// SqlServerReadRuleScenario holds the same scenario in a SQL Server LocalDB database built by the migrations.
// Shares (#3, D3'') are held at the fixed moment Now, so active, revoked and expired ones never change state.
public class ReadRuleScenario : IAsyncLifetime
{
    // Users, keyed by the clearances they hold
    public const string Owner = "owner";                                // Top Secret on Apollo, Secret on HR
    public const string ApolloSecretReader = "apollo-secret-reader";    // Secret on Apollo
    public const string InternalReader = "internal-reader";             // Internal on Apollo and on HR
    public const string HrTopSecretReader = "hr-top-secret-reader";     // Top Secret on HR only
    public const string Admin = "admin";                                // Admin role, no clearance
    public const string UnclearedUser = "uncleared-user";               // no clearance
    // Owners whose clearance changed after they uploaded (D3': the owner has no right on classified items)
    public const string RevokedOwner = "revoked-owner";                 // Secret on Apollo at upload, then revoked: none
    public const string DemotedOwner = "demoted-owner";                 // Secret on Apollo at upload, then Internal on Apollo
    public const string OtherPolicyOwner = "other-policy-owner";        // Secret on Apollo at upload, then Secret on HR only
    public const string ShareRecipient = "share-recipient";             // no clearance; the recipient of most shares

    // Data items, owned by Owner unless the name says otherwise
    public const string OwnerPersonal = "owner-personal";
    public const string OwnerPersonalDeleted = "owner-personal-deleted";
    public const string ApolloPublic = "apollo-public";
    public const string ApolloConfidential = "apollo-confidential";
    public const string ApolloSecret = "apollo-secret";
    public const string ApolloSecretDeleted = "apollo-secret-deleted";
    public const string ApolloTopSecret = "apollo-top-secret";
    public const string HrInternal = "hr-internal";
    public const string HrSecretDeleted = "hr-secret-deleted";
    public const string ReaderPersonal = "apollo-secret-reader-personal";
    public const string ReaderApolloConfidential = "apollo-secret-reader-apollo-confidential";
    public const string AdminPersonal = "admin-personal";
    public const string RevokedOwnerPersonal = "revoked-owner-personal";
    public const string RevokedOwnerApolloConfidential = "revoked-owner-apollo-confidential";
    public const string DemotedOwnerApolloConfidential = "demoted-owner-apollo-confidential";
    public const string OtherPolicyOwnerApolloConfidential = "other-policy-owner-apollo-confidential";
    // Owner's items shared with ShareRecipient (unless the name says otherwise); the name gives the share's state
    public const string SharedWithoutExpiry = "shared-without-expiry";
    public const string SharedUntilLater = "shared-until-later";
    public const string SharedRevoked = "shared-revoked";
    public const string SharedExpired = "shared-expired";
    public const string SharedExpiringNow = "shared-expiring-exactly-now";
    public const string SharedRevokedThenAgain = "shared-revoked-then-shared-again";
    public const string SharedWithInternalReader = "shared-with-internal-reader";
    public const string SharedDeleted = "shared-deleted";
    // Apollo Secret, actively shared with ShareRecipient, InternalReader and ApolloSecretReader
    public const string SharedApolloSecret = "shared-apollo-secret";

    // The read rule's now for every share of the scenario (UTC)
    public static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private const string ConnectionString = "DataSource=:memory:";
    private const string OrganizationName = "Read rule organization";
    private const string ApolloPolicyName = "Project Apollo";
    private const string HrPolicyName = "HR";
    private const string ClearanceName = "read rule clearance";
    private const string EmailDomain = "@example.com";
    private const string HashedPassword = "hash";
    private const string Content = "eA==";
    private const long Size = 1;

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);
    private static readonly DateTime SharedAt = Now - OneDay * 2;
    private static readonly DateTime RevokedAt = Now - OneDay;

    private static readonly ClassificationLevel Public = ClassificationLevel.FindStandard(0)!;
    private static readonly ClassificationLevel Internal = ClassificationLevel.FindStandard(1)!;
    private static readonly ClassificationLevel Confidential = ClassificationLevel.FindStandard(2)!;
    private static readonly ClassificationLevel Secret = ClassificationLevel.FindStandard(3)!;
    private static readonly ClassificationLevel TopSecret = ClassificationLevel.FindStandard(4)!;

    private readonly SqliteConnection connection = new(ConnectionString);
    private readonly Dictionary<string, User> users = [];
    private readonly Dictionary<string, DataItem> dataItems = [];
    private readonly List<Clearance> clearances = [];
    private readonly List<Share> shares = [];
    private readonly Organization organization = Organization.Create(OrganizationName);
    private readonly Policy apollo;
    private readonly Policy hr;

    public ReadRuleScenario()
    {
        apollo = Policy.Create(ApolloPolicyName, organization.Id);
        hr = Policy.Create(HrPolicyName, organization.Id);
    }

    public IReadOnlyDictionary<string, User> Users => users;

    public IReadOnlyDictionary<string, DataItem> DataItems => dataItems;

    // Every clearance of every user; the read rule must ignore the ones held by someone else
    public IReadOnlyList<Clearance> AllClearances => clearances;

    // Every share of every user; the read rule must ignore the ones of another item or another recipient
    public IReadOnlyList<Share> AllShares => shares;

    public IReadOnlyList<Clearance> ClearancesOf(string userKey) =>
        clearances.Where(clearance => clearance.UserId == users[userKey].Id).ToList();

    // A fresh context on the shared open connection, so reads never see tracked seed rows
    public virtual DContext CreateContext() =>
        new(new DbContextOptionsBuilder<DContext>().UseSqlite(connection).Options);

    public async Task InitializeAsync()
    {
        if (!await OpenAsync()) return;
        BuildUsers();
        BuildClearances();
        BuildDataItems();
        ChangeClearancesAfterUpload();
        BuildShares();

        await using var db = CreateContext();
        await CreateSchemaAsync(db);
        Persist(db);
        await db.SaveChangesAsync();
    }

    public virtual async Task DisposeAsync() => await connection.DisposeAsync();

    // False where the database is not available; the scenario then stays empty and its tests are skipped
    protected virtual async Task<bool> OpenAsync()
    {
        await connection.OpenAsync();
        return true;
    }

    protected virtual Task CreateSchemaAsync(DContext db) => db.Database.EnsureCreatedAsync();

    private void BuildUsers()
    {
        foreach (var key in new[] { Owner, ApolloSecretReader, InternalReader, HrTopSecretReader, UnclearedUser,
                     RevokedOwner, DemotedOwner, OtherPolicyOwner, ShareRecipient })
            users[key] = User.Register(key + EmailDomain, HashedPassword);

        users[Admin] = User.CreateAdmin(Admin + EmailDomain, HashedPassword);
    }

    private void BuildClearances()
    {
        Grant(Owner, apollo, TopSecret);
        Grant(Owner, hr, Secret);
        Grant(ApolloSecretReader, apollo, Secret);
        Grant(InternalReader, apollo, Internal);
        Grant(InternalReader, hr, Internal);
        Grant(HrTopSecretReader, hr, TopSecret);
        Grant(RevokedOwner, apollo, Secret);
        Grant(DemotedOwner, apollo, Secret);
        Grant(OtherPolicyOwner, apollo, Secret);
    }

    private void BuildDataItems()
    {
        AddPersonal(OwnerPersonal, Owner);
        AddPersonal(OwnerPersonalDeleted, Owner, deleted: true);
        AddClassified(ApolloPublic, Owner, apollo, Public);
        AddClassified(ApolloConfidential, Owner, apollo, Confidential);
        AddClassified(ApolloSecret, Owner, apollo, Secret);
        AddClassified(ApolloSecretDeleted, Owner, apollo, Secret, deleted: true);
        AddClassified(ApolloTopSecret, Owner, apollo, TopSecret);
        AddClassified(HrInternal, Owner, hr, Internal);
        AddClassified(HrSecretDeleted, Owner, hr, Secret, deleted: true);
        AddPersonal(ReaderPersonal, ApolloSecretReader);
        AddClassified(ReaderApolloConfidential, ApolloSecretReader, apollo, Confidential);
        AddPersonal(AdminPersonal, Admin);
        AddPersonal(RevokedOwnerPersonal, RevokedOwner);
        AddClassified(RevokedOwnerApolloConfidential, RevokedOwner, apollo, Confidential);
        AddClassified(DemotedOwnerApolloConfidential, DemotedOwner, apollo, Confidential);
        AddClassified(OtherPolicyOwnerApolloConfidential, OtherPolicyOwner, apollo, Confidential);
        foreach (var key in new[] { SharedWithoutExpiry, SharedUntilLater, SharedRevoked, SharedExpired,
                     SharedExpiringNow, SharedRevokedThenAgain, SharedWithInternalReader })
            AddPersonal(key, Owner);
        AddPersonal(SharedDeleted, Owner, deleted: true);
        AddClassified(SharedApolloSecret, Owner, apollo, Secret);
    }

    // Shares as the owner gave them; a revoked share is revoked before now, an expired one expired before now
    private void BuildShares()
    {
        AddShare(SharedWithoutExpiry, ShareRecipient, expiresAt: null);
        AddShare(SharedUntilLater, ShareRecipient, Now + OneDay);
        RevokeShare(AddShare(SharedRevoked, ShareRecipient, Now + OneDay));
        AddShare(SharedExpired, ShareRecipient, Now - OneDay);
        AddShare(SharedExpiringNow, ShareRecipient, Now);
        RevokeShare(AddShare(SharedRevokedThenAgain, ShareRecipient, expiresAt: null));
        AddShare(SharedRevokedThenAgain, ShareRecipient, expiresAt: null);
        AddShare(SharedWithInternalReader, InternalReader, expiresAt: null);
        AddShare(SharedDeleted, ShareRecipient, expiresAt: null);
        AddShare(SharedApolloSecret, ShareRecipient, expiresAt: null);
        AddShare(SharedApolloSecret, InternalReader, expiresAt: null);
        AddShare(SharedApolloSecret, ApolloSecretReader, expiresAt: null);
    }

    private Share AddShare(string itemKey, string recipientKey, DateTime? expiresAt)
    {
        var item = dataItems[itemKey];
        var created = Share.Create(item.Id, users[recipientKey].Id, item.OwnerUserId, SharedAt, expiresAt);
        if (created.IsFailure) throw new InvalidOperationException($"Scenario share of '{itemKey}' could not be created");

        shares.Add(created.Value);
        return created.Value;
    }

    private static void RevokeShare(Share share)
    {
        if (share.Revoke(RevokedAt).IsFailure) throw new InvalidOperationException("Scenario share could not be revoked");
    }

    // Upload needs a clearance (D2), so these owners lose or change it only after their items exist.
    // Runs before Persist, so the entity data and the persisted rows hold the same clearances.
    private void ChangeClearancesAfterUpload()
    {
        Revoke(RevokedOwner);
        Revoke(DemotedOwner);
        Grant(DemotedOwner, apollo, Internal);
        Revoke(OtherPolicyOwner);
        Grant(OtherPolicyOwner, hr, Secret);
    }

    private void Revoke(string userKey) => clearances.RemoveAll(clearance => clearance.UserId == users[userKey].Id);

    private void Grant(string userKey, Policy policy, ClassificationLevel level) =>
        clearances.Add(Clearance.Grant(ClearanceName, users[userKey].Id, policy.Id, level));

    private void AddPersonal(string key, string ownerKey, bool deleted = false) =>
        Add(key, DataItem.CreatePersonal(key, Size, Content, users[ownerKey].Id), deleted);

    private void AddClassified(
        string key, string ownerKey, Policy policy, ClassificationLevel level, bool deleted = false)
    {
        var created = DataItem.CreateClassified(
            key, Size, Content, users[ownerKey].Id, policy.Id, level, ClearancesOf(ownerKey));
        if (created.IsFailure) throw new InvalidOperationException($"Scenario item '{key}' could not be classified");

        Add(key, created.Value, deleted);
    }

    private void Add(string key, DataItem item, bool deleted)
    {
        if (deleted && item.MarkDeleted(item.OwnerUserId, DeletionRights.WithoutOrganization).IsFailure)
            throw new InvalidOperationException($"Scenario item '{key}' could not be deleted");

        dataItems[key] = item;
    }

    // The persisted rows mirror the entities field by field, with the same ids
    private void Persist(DContext db)
    {
        var levelRows = ClassificationLevel.Standard.ToDictionary(
            level => level.Priority,
            level => new DbClassificationLevel { Name = level.Name, Priority = level.Priority });
        db.ClassificationLevels.AddRange(levelRows.Values);

        db.Organizations.Add(new DbOrganization { Id = organization.Id, Name = organization.Name });
        db.Policies.AddRange(new[] { apollo, hr }.Select(policy =>
            new DbPolicy { Id = policy.Id, Name = policy.Name, OrganizationId = policy.OrganizationId }));
        db.Users.AddRange(users.Values.Select(user =>
            new DbUser { Id = user.Id, Email = user.Email, HashedPassword = user.HashedPassword, Role = user.Role }));
        db.Clearances.AddRange(clearances.Select(clearance => new DbClearance
        {
            Id = clearance.Id,
            Name = clearance.Name,
            UserId = clearance.UserId,
            PolicyId = clearance.PolicyId,
            ClassificationLevel = levelRows[clearance.Level.Priority]
        }));
        db.DataItems.AddRange(dataItems.Values.Select(ToRow));
        db.Shares.AddRange(shares.Select(share => new DbShare
        {
            Id = share.Id,
            DataItemId = share.DataItemId,
            RecipientUserId = share.RecipientUserId,
            SharedByUserId = share.SharedByUserId,
            SharedAt = share.SharedAt,
            ExpiresAt = share.ExpiresAt,
            RevokedAt = share.RevokedAt
        }));
    }

    private static DbDataItem ToRow(DataItem item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Size = item.Size,
        Content = item.Content,
        OwnerUserId = item.OwnerUserId,
        SecurityMarking = item.SecurityMarking,
        PolicyId = item.PolicyId,
        ClassificationPriority = item.ClassificationPriority,
        IsDeleted = item.IsDeleted
    };
}
