using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features.Administration.CreateAccount;
using DataTrustHub.Features.Administration.CreateClearance;
using DataTrustHub.Features.Administration.DeleteAccount;
using DataTrustHub.Features.Administration.DeleteClearance;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.SharedKernel;
using Xunit;

namespace DataTrustHub.Features.Tests.Administration;

// ADR-0012 step 3b-2: the account and clearance commands run on repositories and commit exactly once,
// only on success. The handlers are built directly with fakes, so no database is involved.
public class AccountClearanceCommandHandlerTests
{
    private const string Email = "Handler.User@Example.com";
    private const string NormalizedEmail = "handler.user@example.com";
    private const string Password = "Password1!";
    private const string ClearanceName = "Handler clearance";
    private const string LevelName = "Secret";
    private const int LevelPriority = 2;
    private const string ItemName = "Handler classified item";
    private const long ItemSize = 1;
    private const string ItemContent = "eA==";

    private readonly FakeUserRepository _users = new();
    private readonly FakePolicyRepository _policies = new();
    private readonly FakeClearanceRepository _clearances = new();
    private readonly FakeDataItemRepository _dataItems = new();
    private readonly FakeMembershipRepository _memberships = new();
    private readonly FakePasswordHasher _hasher = new();
    private readonly CountingUnitOfWork _unitOfWork = new();
    private readonly FakeShareRepository _shares;

    private static readonly DateTime SharedAt = new(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);

    // The clearance commands run for an organization admin of the organization (#95 step 3b, C6)
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private readonly Guid _callerId = Guid.NewGuid();

    public AccountClearanceCommandHandlerTests()
    {
        _shares = new FakeShareRepository(() => _unitOfWork.SaveChangesCalls);
    }

    // --- CreateAccount ---

    [Fact]
    public async Task CreateAccount_NewEmail_AddsRegularUserWithNormalizedEmailAndHashedPasswordAndCommitsOnce()
    {
        var result = await CreateAccountHandler().Handle(new CreateAccountCommand(Email, Password), default);

        Assert.True(result.IsSuccess);
        var added = Assert.Single(_users.Added);
        Assert.Equal((result.Value, NormalizedEmail, UserRoles.User), (added.Id, added.Email, added.Role));
        Assert.NotEqual(Password, added.HashedPassword);
        Assert.Equal(PasswordVerificationResult.Success, _hasher.VerifyHashedPassword(added.HashedPassword, Password));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    [Fact]
    public async Task CreateAccount_EmailInUse_FailsWithoutCommit()
    {
        _users.Seed(Email);

        var result = await CreateAccountHandler().Handle(new CreateAccountCommand(Email, Password), default);

        Assert.Equal(AdminErrorCodes.AccountEmailAlreadyInUse, result.Error.Code);
        Assert.Empty(_users.Added);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    // --- DeleteAccount ---

    [Fact]
    public async Task DeleteAccount_Existing_StagesWholeCascadeInOneCommit()
    {
        var user = _users.Seed(Email);
        var clearance = _clearances.Seed(user.Id, Guid.NewGuid());
        var otherClearance = _clearances.Seed(Guid.NewGuid(), Guid.NewGuid());
        var activeItem = _dataItems.Seed(user.Id);
        _dataItems.Seed(user.Id, isDeleted: true);
        _dataItems.Seed(Guid.NewGuid());

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(user.Id, Guid.NewGuid()), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, Assert.Single(_users.Removed).Id);
        Assert.Equal(clearance.Id, Assert.Single(_clearances.Removed).Id);
        Assert.DoesNotContain(otherClearance, _clearances.Removed);
        var updated = Assert.Single(_dataItems.Updated);
        Assert.Equal(activeItem.Id, updated.Id);
        Assert.True(updated.IsDeleted);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // AC5 of #95 step 2b: every membership of the user ends in the same save; other users' memberships stay
    [Fact]
    public async Task DeleteAccount_UserWithMemberships_RemovesEveryMembershipInTheSameCommit()
    {
        var user = _users.Seed(Email);
        var orgAdminMembership = _memberships.Seed(Membership.AppointOrgAdmin(user.Id, Guid.NewGuid()));
        var memberMembership = _memberships.Seed(Membership.AddMember(user.Id, Guid.NewGuid()));
        var guestMembership = _memberships.Seed(Membership.AddGuest(user.Id, Guid.NewGuid()));
        var otherUsersMembership = _memberships.Seed(Membership.AddMember(Guid.NewGuid(), memberMembership.OrganizationId));

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(user.Id, Guid.NewGuid()), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new HashSet<Guid> { orgAdminMembership.Id, memberMembership.Id, guestMembership.Id },
            _memberships.Removed.Select(m => m.Id).ToHashSet());
        Assert.DoesNotContain(otherUsersMembership, _memberships.Removed);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // U5' (#95 step 4b): classified items stay with their organization; only personal ones are soft-deleted
    [Fact]
    public async Task DeleteAccount_ClassifiedItems_AreNotTouched()
    {
        var user = _users.Seed(Email);
        var personalItem = _dataItems.Seed(user.Id);
        var classifiedItem = SeedClassifiedItem(user.Id);

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(user.Id, Guid.NewGuid()), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(personalItem.Id, Assert.Single(_dataItems.Updated).Id);
        Assert.False(classifiedItem.IsDeleted);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // M2 does not block deleting an account: the organization's last organization admin goes too
    [Fact]
    public async Task DeleteAccount_LastOrgAdminOfOrganization_StillDeletesAndRemovesTheMembership()
    {
        var user = _users.Seed(Email);
        var lastOrgAdmin = _memberships.Seed(Membership.AppointOrgAdmin(user.Id, Guid.NewGuid()));

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(user.Id, Guid.NewGuid()), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(lastOrgAdmin.Id, Assert.Single(_memberships.Removed).Id);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // AC4 of #3 step 2 (ADR-0015): the shares the user received and the shares they gave go in the same single
    // save as the rest of the cascade; other users' shares stay
    [Fact]
    public async Task DeleteAccount_UserWithShares_RemovesSharesReceivedAndGivenInTheSameCommit()
    {
        var user = _users.Seed(Email);
        var received = _shares.Seed(Guid.NewGuid(), user.Id, Guid.NewGuid(), SharedAt);
        var given = _shares.Seed(Guid.NewGuid(), Guid.NewGuid(), user.Id, SharedAt);
        var otherUsers = _shares.Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), SharedAt);

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(user.Id, Guid.NewGuid()), default);

        Assert.True(result.IsSuccess);
        Assert.Equal((user.Id, 0), Assert.Single(_shares.RemoveAllForUserCalls));
        Assert.Equal(new HashSet<Share> { received, given }, _shares.Removed.ToHashSet());
        Assert.Equal(otherUsers, Assert.Single(_shares.Stored));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // AC5 of #3 step 2: a refused account deletion removes no shares
    [Fact]
    public async Task DeleteAccount_OwnAccountWithShares_RemovesNoShares()
    {
        var admin = _users.Seed(Email);
        _shares.Seed(Guid.NewGuid(), admin.Id, Guid.NewGuid(), SharedAt);
        _shares.Seed(Guid.NewGuid(), Guid.NewGuid(), admin.Id, SharedAt);

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(admin.Id, admin.Id), default);

        Assert.Equal(AdminErrorCodes.AccountCannotDeleteOwnAccount, result.Error.Code);
        Assert.Equal(2, _shares.Stored.Count);
        AssertNothingStagedForAccountDelete();
    }

    [Fact]
    public async Task DeleteAccount_Missing_FailsWithoutStagingOrCommit()
    {
        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(Guid.NewGuid(), Guid.NewGuid()), default);

        Assert.Equal(AdminErrorCodes.AccountNotFound, result.Error.Code);
        AssertNothingStagedForAccountDelete();
    }

    [Fact]
    public async Task DeleteAccount_OwnAccount_FailsWithoutStagingOrCommit()
    {
        var admin = _users.Seed(Email);
        _clearances.Seed(admin.Id, Guid.NewGuid());
        _memberships.Seed(Membership.AddMember(admin.Id, Guid.NewGuid()));
        var item = _dataItems.Seed(admin.Id);

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(admin.Id, admin.Id), default);

        Assert.Equal(AdminErrorCodes.AccountCannotDeleteOwnAccount, result.Error.Code);
        Assert.False(item.IsDeleted);
        AssertNothingStagedForAccountDelete();
    }

    // Documented in the spec: the account is loaded first, so a requester whose own account is gone gets 404
    [Fact]
    public async Task DeleteAccount_OwnAccountThatNoLongerExists_ReportsNotFound()
    {
        var goneId = Guid.NewGuid();

        var result = await DeleteAccountHandler().Handle(new DeleteAccountCommand(goneId, goneId), default);

        Assert.Equal(AdminErrorCodes.AccountNotFound, result.Error.Code);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    // --- CreateClearance (since #95 step 3b: an organization admin grants on a policy of their organization) ---

    [Fact]
    public async Task CreateClearance_KnownUserAndPolicy_AddsClearanceAndCommitsOnce()
    {
        var user = SeedMemberUser();
        var policy = _policies.Seed("Handler policy", OrganizationId);

        var result = await CreateClearanceHandler().Handle(ClearanceCommand(user.Id, policy.Id), default);

        Assert.True(result.IsSuccess);
        var added = Assert.Single(_clearances.Added);
        Assert.Equal(
            (result.Value, ClearanceName, user.Id, policy.Id, LevelName, LevelPriority),
            (added.Id, added.Name, added.UserId, added.PolicyId, added.Level.Name, added.Level.Priority));
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // Both user and policy are unknown: since #95 step 3b the policy check comes first (AC2 order)
    [Fact]
    public async Task CreateClearance_UnknownUserAndPolicy_ReportsPolicyFirst()
    {
        var result = await CreateClearanceHandler().Handle(ClearanceCommand(Guid.NewGuid(), Guid.NewGuid()), default);

        AssertClearanceNotCreated(result, AdminErrorCodes.ClearancePolicyNotFound);
    }

    // The user is unknown but a clearance already links the ids: the user check must still win
    [Fact]
    public async Task CreateClearance_UnknownUserAlreadyGranted_ReportsUserFirst()
    {
        var unknownUserId = Guid.NewGuid();
        var policy = _policies.Seed("Handler policy", OrganizationId);
        _clearances.Seed(unknownUserId, policy.Id);

        var result = await CreateClearanceHandler().Handle(ClearanceCommand(unknownUserId, policy.Id), default);

        AssertClearanceNotCreated(result, AdminErrorCodes.ClearanceUserNotFound);
    }

    // The policy is unknown but a clearance already links the ids: the policy check must win
    [Fact]
    public async Task CreateClearance_UnknownPolicyAlreadyGranted_ReportsPolicyBeforeGranted()
    {
        var user = SeedMemberUser();
        var unknownPolicyId = Guid.NewGuid();
        _clearances.Seed(user.Id, unknownPolicyId);

        var result = await CreateClearanceHandler().Handle(ClearanceCommand(user.Id, unknownPolicyId), default);

        AssertClearanceNotCreated(result, AdminErrorCodes.ClearancePolicyNotFound);
    }

    [Fact]
    public async Task CreateClearance_AlreadyGranted_FailsWithoutCommit()
    {
        var user = SeedMemberUser();
        var policy = _policies.Seed("Handler policy", OrganizationId);
        _clearances.Seed(user.Id, policy.Id);

        var result = await CreateClearanceHandler().Handle(ClearanceCommand(user.Id, policy.Id), default);

        AssertClearanceNotCreated(result, AdminErrorCodes.ClearanceAlreadyGranted);
    }

    // --- DeleteClearance ---

    [Fact]
    public async Task DeleteClearance_Existing_RemovesClearanceAndCommitsOnce()
    {
        var policy = _policies.Seed("Handler policy", OrganizationId);
        var clearance = _clearances.Seed(Guid.NewGuid(), policy.Id);

        var result = await DeleteClearanceHandler().Handle(DeleteCommand(clearance.Id), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(clearance.Id, Assert.Single(_clearances.Removed).Id);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    [Fact]
    public async Task DeleteClearance_Unknown_FailsWithoutCommit()
    {
        var result = await DeleteClearanceHandler().Handle(DeleteCommand(Guid.NewGuid()), default);

        Assert.Equal(AdminErrorCodes.ClearanceNotFound, result.Error.Code);
        Assert.Empty(_clearances.Removed);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    // --- helpers ---

    private CreateClearanceCommand ClearanceCommand(Guid userId, Guid policyId) =>
        new(OrganizationId, _callerId, userId, policyId, ClearanceName, LevelName, LevelPriority);

    private DeleteClearanceCommand DeleteCommand(Guid clearanceId) => new(OrganizationId, _callerId, clearanceId);

    // A registered user with a membership in the organization (C5)
    private User SeedMemberUser()
    {
        var user = _users.Seed(Email);
        _memberships.Seed(Membership.AddMember(user.Id, OrganizationId));
        return user;
    }

    // A classified item the user uploaded within their clearance on a policy
    private DataItem SeedClassifiedItem(Guid ownerId)
    {
        var policyId = Guid.NewGuid();
        var level = new ClassificationLevel(LevelName, LevelPriority);
        var item = DataItem.CreateClassified(
            ItemName, ItemSize, ItemContent, ownerId, policyId, level, [Clearance.Grant(ClearanceName, ownerId, policyId, level)]).Value;
        _dataItems.Stored.Add(item);
        return item;
    }

    private void AssertNothingStagedForAccountDelete()
    {
        Assert.Empty(_users.Removed);
        Assert.Empty(_clearances.Removed);
        Assert.Empty(_dataItems.Updated);
        Assert.Empty(_memberships.Removed);
        Assert.Empty(_shares.RemoveAllForUserCalls);
        Assert.Empty(_shares.Removed);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    private void AssertClearanceNotCreated(Result<Guid> result, string expectedCode)
    {
        Assert.Equal(expectedCode, result.Error.Code);
        Assert.Empty(_clearances.Added);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    private CreateAccountHandler CreateAccountHandler() => new(_users, _hasher, _unitOfWork);

    private DeleteAccountHandler DeleteAccountHandler() => new(_users, _clearances, _dataItems, _memberships, _shares, _unitOfWork);

    private CreateClearanceHandler CreateClearanceHandler()
    {
        SeedCallerAsOrgAdmin();
        return new(_memberships, _users, _policies, _clearances, _unitOfWork);
    }

    private DeleteClearanceHandler DeleteClearanceHandler()
    {
        SeedCallerAsOrgAdmin();
        return new(_memberships, _policies, _clearances, _unitOfWork);
    }

    private void SeedCallerAsOrgAdmin() => _memberships.Seed(Membership.AppointOrgAdmin(_callerId, OrganizationId));
}
