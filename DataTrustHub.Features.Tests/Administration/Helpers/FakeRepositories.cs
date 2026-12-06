using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Organizations;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.Registrations;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;

namespace DataTrustHub.Features.Tests.Administration.Helpers;

// In-memory fakes for handler-level tests: they record what a handler staged,
// and the unit of work counts how many times it was asked to commit

internal sealed class CountingUnitOfWork : IUnitOfWork
{
    internal int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCalls++;
        return Task.FromResult(0);
    }
}

// Simulates M1 under concurrency: another request saved the same membership first, so the unique
// index rejects this save, as DContext reports it
internal sealed class UniqueViolationUnitOfWork : IUnitOfWork
{
    internal int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCalls++;
        throw new UniqueConstraintViolationException(new InvalidOperationException());
    }
}

// A save that fails for a reason other than a unique index (e.g. the database is gone): a use case must not
// turn it into its conflict error (#121)
internal sealed class FailingUnitOfWork : IUnitOfWork
{
    internal const string FailureMessage = "Simulated save failure that is not a unique-index violation.";

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(FailureMessage);
}

internal sealed class FakeMembershipRepository : IMembershipRepository
{
    internal List<Membership> Stored { get; } = [];
    internal List<Membership> Added { get; } = [];
    internal List<Membership> Updated { get; } = [];
    internal List<Membership> Removed { get; } = [];

    internal Membership Seed(Membership membership)
    {
        Stored.Add(membership);
        return membership;
    }

    public Task<Membership?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(m => m.Id == id));

    public Task<Membership?> GetAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(m => m.UserId == userId && m.OrganizationId == organizationId));

    public Task<bool> ExistsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(m => m.UserId == userId && m.OrganizationId == organizationId));

    public Task<int> CountOrgAdminsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Count(m => m.OrganizationId == organizationId && m.Role.IsOrgAdmin));

    public Task<IReadOnlyList<Membership>> ListForOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Membership>>(Stored.Where(m => m.OrganizationId == organizationId).ToList());

    public Task<IReadOnlyList<Membership>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Membership>>(Stored.Where(m => m.UserId == userId).ToList());

    public void Add(Membership membership) => Added.Add(membership);

    public Task UpdateAsync(Membership membership, CancellationToken cancellationToken)
    {
        Updated.Add(membership);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Membership membership, CancellationToken cancellationToken)
    {
        Removed.Add(membership);
        return Task.CompletedTask;
    }
}

internal sealed class FakeOrganizationRepository : IOrganizationRepository
{
    internal List<Organization> Stored { get; } = [];
    internal List<Organization> Added { get; } = [];
    internal List<Organization> Updated { get; } = [];
    internal List<Organization> Removed { get; } = [];

    internal Organization Seed(string name)
    {
        var organization = Organization.Create(name);
        Stored.Add(organization);
        return organization;
    }

    public Task<Organization?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(o => o.Id == id));

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(o => o.Id == id));

    public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(o => o.Name == name));

    public Task<bool> NameExistsForOtherAsync(string name, Guid excludingOrganizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(o => o.Id != excludingOrganizationId && o.Name == name));

    public void Add(Organization organization) => Added.Add(organization);

    public Task UpdateAsync(Organization organization, CancellationToken cancellationToken)
    {
        Updated.Add(organization);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Organization organization, CancellationToken cancellationToken)
    {
        Removed.Add(organization);
        return Task.CompletedTask;
    }
}

internal sealed class FakePolicyRepository : IPolicyRepository
{
    internal List<Policy> Stored { get; } = [];
    internal List<Policy> Added { get; } = [];
    internal List<Policy> Updated { get; } = [];
    internal List<Policy> Removed { get; } = [];

    internal Policy Seed(string name, Guid organizationId)
    {
        var policy = Policy.Create(name, organizationId);
        Stored.Add(policy);
        return policy;
    }

    public Task<Policy?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(p => p.Id == id));

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(p => p.Id == id));

    public Task<bool> NameExistsInOrganizationAsync(string name, Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(p => p.Name == name && p.OrganizationId == organizationId));

    public Task<bool> NameExistsForOtherInOrganizationAsync(
        string name, Guid organizationId, Guid excludingPolicyId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(p => p.Id != excludingPolicyId && p.Name == name && p.OrganizationId == organizationId));

    public Task<bool> AnyInOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(p => p.OrganizationId == organizationId));

    public Task<IReadOnlyList<Guid>> ListIdsInOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Stored.Where(p => p.OrganizationId == organizationId).Select(p => p.Id).ToList());

    public void Add(Policy policy) => Added.Add(policy);

    public Task UpdateAsync(Policy policy, CancellationToken cancellationToken)
    {
        Updated.Add(policy);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Policy policy, CancellationToken cancellationToken)
    {
        Removed.Add(policy);
        return Task.CompletedTask;
    }
}

internal sealed class FakeClearanceRepository : IClearanceRepository
{
    // Marks a policy as having clearances without seeding a full clearance (policy delete checks)
    internal HashSet<Guid> PoliciesWithClearances { get; } = [];
    internal List<Clearance> Stored { get; } = [];
    internal List<Clearance> Added { get; } = [];
    internal List<Clearance> Updated { get; } = [];
    internal List<Clearance> Removed { get; } = [];

    internal Clearance Seed(Guid userId, Guid policyId)
    {
        var clearance = Clearance.Grant("Seeded clearance", userId, policyId, new ClassificationLevel("Secret", 2));
        Stored.Add(clearance);
        return clearance;
    }

    public Task<bool> AnyForPolicyAsync(Guid policyId, CancellationToken cancellationToken) =>
        Task.FromResult(PoliciesWithClearances.Contains(policyId) || Stored.Any(c => c.PolicyId == policyId));

    public Task<Clearance?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(c => c.Id == id));

    public Task<IReadOnlyList<Clearance>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Clearance>>(Stored.Where(c => c.UserId == userId).ToList());

    public Task<bool> ExistsAsync(Guid userId, Guid policyId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(c => c.UserId == userId && c.PolicyId == policyId));

    public Task AddAsync(Clearance clearance, CancellationToken cancellationToken)
    {
        Added.Add(clearance);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Clearance clearance, CancellationToken cancellationToken)
    {
        Updated.Add(clearance);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Clearance clearance, CancellationToken cancellationToken)
    {
        Removed.Add(clearance);
        return Task.CompletedTask;
    }
}

internal sealed class FakeUserRepository : IUserRepository
{
    internal List<User> Stored { get; } = [];
    internal List<User> Added { get; } = [];
    internal List<User> Removed { get; } = [];
    internal List<User> Updated { get; } = [];

    internal User Seed(string email) => Store(User.Register(email, FakePasswordHasher.HashPrefix + email));

    internal User SeedAdmin(string email) => Store(User.CreateAdmin(email, FakePasswordHasher.HashPrefix + email));

    private User Store(User user)
    {
        Stored.Add(user);
        return user;
    }

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(u => u.Id == id));

    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(u => u.Email == EmailAddress.From(email).Value));

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(u => u.Id == id));

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(u => u.Email == EmailAddress.From(email).Value));

    public void Add(User user) => Added.Add(user);

    public Task UpdateAsync(User user, CancellationToken cancellationToken)
    {
        Updated.Add(user);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(User user, CancellationToken cancellationToken)
    {
        Removed.Add(user);
        return Task.CompletedTask;
    }
}

internal sealed class FakeDataItemRepository : IDataItemRepository
{
    internal List<DataItem> Stored { get; } = [];
    internal List<DataItem> Updated { get; } = [];

    internal DataItem Seed(Guid ownerUserId, bool isDeleted = false)
    {
        var item = DataItem.CreatePersonal("seeded.txt", 1, "AA==", ownerUserId);
        if (isDeleted) item.MarkDeleted(ownerUserId, DeletionRights.WithoutOrganization);
        Stored.Add(item);
        return item;
    }

    public Task<DataItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(d => d.Id == id));

    public Task<IReadOnlyList<DataItem>> ListActiveOwnedByAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DataItem>>(
            Stored.Where(d => d.OwnerUserId == ownerUserId && !d.IsDeleted).ToList());

    public void Add(DataItem dataItem) => throw new NotSupportedException();

    public Task UpdateAsync(DataItem dataItem, CancellationToken cancellationToken)
    {
        Updated.Add(dataItem);
        return Task.CompletedTask;
    }
}

// Registration requests in memory, with the port's semantics: emails compared normalized (U7), the purge
// deletes the requests made before the given time at once (outside the unit of work) and is recorded
internal sealed class FakeRegistrationRequestRepository : IRegistrationRequestRepository
{
    internal List<RegistrationRequest> Stored { get; } = [];
    internal List<RegistrationRequest> Added { get; } = [];
    internal List<RegistrationRequest> Removed { get; } = [];
    internal List<DateTime> PurgeCutoffs { get; } = [];

    internal RegistrationRequest Seed(string email, DateTime requestedAt)
    {
        var request = RegistrationRequest.Submit(email, FakePasswordHasher.HashPrefix + email, requestedAt);
        Stored.Add(request);
        return request;
    }

    public Task<RegistrationRequest?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(r => r.Id == id));

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(r => r.Email == EmailAddress.From(email).Value));

    public Task<int> CountAsync(CancellationToken cancellationToken) => Task.FromResult(Stored.Count);

    public Task<int> RemoveExpiredAsync(DateTime requestedBefore, CancellationToken cancellationToken)
    {
        PurgeCutoffs.Add(requestedBefore);
        return Task.FromResult(Stored.RemoveAll(r => r.RequestedAt < requestedBefore));
    }

    public void Add(RegistrationRequest request) => Added.Add(request);

    public Task RemoveAsync(RegistrationRequest request, CancellationToken cancellationToken)
    {
        Removed.Add(request);
        return Task.CompletedTask;
    }
}

// A recognisable, reversible "hash" so tests can tell a hashed password from a plain one. A hash with the
// legacy prefix stands for a password hash in an older format: it verifies as SuccessRehashNeeded (#167).
// Counts the HashPassword calls, so a test can see the timing-equalising work of sign-in
internal sealed class FakePasswordHasher : IPasswordHasher
{
    internal const string HashPrefix = "hashed:";
    internal const string LegacyHashPrefix = "legacy:";

    internal int HashPasswordCalls { get; private set; }

    public string HashPassword(string password)
    {
        HashPasswordCalls++;
        return HashPrefix + password;
    }

    public PasswordVerificationResult VerifyHashedPassword(string hashedPassword, string providedPassword)
    {
        if (hashedPassword == HashPrefix + providedPassword) return PasswordVerificationResult.Success;
        if (hashedPassword == LegacyHashPrefix + providedPassword) return PasswordVerificationResult.SuccessRehashNeeded;
        return PasswordVerificationResult.Failed;
    }
}

// Shares in memory, with the port's semantics for the two cascades (ADR-0015): revoking an item's shares goes
// through Share.Revoke, so a share already revoked keeps its time; removing a user's shares takes those where the
// user is the recipient or the one who shared. Each cascade call is recorded with the commits made before it, so a
// test sees whether it was staged for the use case's single save
internal sealed class FakeShareRepository(Func<int> commitsSoFar) : IShareRepository
{
    internal List<Share> Stored { get; } = [];
    internal List<Share> Removed { get; } = [];
    internal List<(Guid DataItemId, DateTime RevokedAt, int CommitsBefore)> RevokeAllForDataItemCalls { get; } = [];
    internal List<(Guid UserId, int CommitsBefore)> RemoveAllForUserCalls { get; } = [];

    internal Share Seed(Guid dataItemId, Guid recipientUserId, Guid sharedByUserId, DateTime sharedAt)
    {
        var share = Share.Create(dataItemId, recipientUserId, sharedByUserId, sharedAt, expiresAt: null).Value;
        Stored.Add(share);
        return share;
    }

    public Task<Share?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(s => s.Id == id));

    public Task<bool> HasActiveAsync(Guid dataItemId, Guid recipientUserId, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(s => s.DataItemId == dataItemId && s.RecipientUserId == recipientUserId && s.IsActiveAt(now)));

    public void Add(Share share) => Stored.Add(share);

    public Task UpdateAsync(Share share, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RevokeAllForDataItemAsync(Guid dataItemId, DateTime revokedAt, CancellationToken cancellationToken)
    {
        RevokeAllForDataItemCalls.Add((dataItemId, revokedAt, commitsSoFar()));
        foreach (var share in Stored.Where(s => s.DataItemId == dataItemId))
            share.Revoke(revokedAt);
        return Task.CompletedTask;
    }

    public Task RemoveAllForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        RemoveAllForUserCalls.Add((userId, commitsSoFar()));
        var removed = Stored.Where(s => s.RecipientUserId == userId || s.SharedByUserId == userId).ToList();
        foreach (var share in removed) Stored.Remove(share);
        Removed.AddRange(removed);
        return Task.CompletedTask;
    }
}
