using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;
using DataTrustHub.Features._Shared.Auditing;
using DataTrustHub.Features.DataManagement.RevokeShare;
using DataTrustHub.Features.DataManagement.ShareDataItem;
using DataTrustHub.Features.Tests.Administration.Helpers;
using DataTrustHub.Features.Tests.Helpers;
using DataTrustHub.SharedKernel;
using Xunit;

namespace DataTrustHub.Features.Tests.DataManagement;

// #3 (ADR-0015, ADR-0031): the ShareDataItem and RevokeShare command handlers built directly on fake repositories.
// Only what the API tests (ShareDataItemTests, RevokeShareTests) cannot pin down: the exact moments from the
// TimeProvider, the S4 boundary at now, one commit, the audit scope on a refusal, and edges the API setup does not reach
public class ShareCommandHandlerTests
{
    private const string FileName = "shared.txt";
    private const string Content = "eA==";
    private const string PolicyName = "Apollo";
    private const string ClearanceName = "c";
    private const string OwnerEmail = "share_owner@example.com";
    private const string RecipientEmail = "share_recipient@example.com";

    private static readonly DateTimeOffset Start = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);
    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);
    private static readonly ClassificationLevel Confidential = ClassificationLevel.FindStandard(2)!;
    private static readonly ClassificationLevel Secret = ClassificationLevel.FindStandard(3)!;

    private readonly TestClock _clock = new(Start);
    private readonly FakeDataItemRepository _dataItems = new();
    private readonly FakePolicyRepository _policies = new();
    private readonly FakeMembershipRepository _memberships = new();
    private readonly FakeUserRepository _users = new();
    private readonly FakeClearanceRepository _clearances = new();
    private readonly FakeShareRepository _shares = new();
    private readonly CountingUnitOfWork _unitOfWork = new();
    private readonly AuditScope _auditScope = new();
    private readonly User _owner;
    private readonly User _recipient;

    public ShareCommandHandlerTests()
    {
        _owner = _users.Seed(OwnerEmail);
        _recipient = _users.Seed(RecipientEmail);
    }

    private DateTime Now => _clock.UtcNow;

    // --- AC1: the share is stored with SharedAt = the TimeProvider's UTC now, in one commit ---

    [Fact]
    public async Task ShareDataItem_OwnerOfPersonalItemWithExpiry_StoresTheShareAtNowAndCommitsOnce()
    {
        var item = SeedPersonal();
        _clock.Advance(OneDay);
        var expiresAt = Now + OneDay;

        var result = await ShareItemAsync(item, RecipientEmail, expiresAt);

        Assert.True(result.IsSuccess);
        var share = Assert.Single(_shares.Added);
        Assert.Equal(
            (result.Value, item.Id, _recipient.Id, _owner.Id, (Start + OneDay).UtcDateTime, (DateTime?)expiresAt, (DateTime?)null),
            (share.Id, share.DataItemId, share.RecipientUserId, share.SharedByUserId, share.SharedAt, share.ExpiresAt, share.RevokedAt));
        Assert.Equal(DateTimeKind.Utc, share.SharedAt.Kind);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // --- AC3 (S1): the membership must be in the organization of the item's policy, not any organization ---

    [Fact]
    public async Task ShareDataItem_ClassifiedOwnerMemberOfAnotherOrganizationOnly_ReturnsDataItemNotFound()
    {
        var (item, _) = SeedClassified();
        _memberships.Seed(Membership.AddMember(_owner.Id, Guid.NewGuid()));
        _clearances.Stored.Add(Clearance.Grant(ClearanceName, _recipient.Id, item.PolicyId!.Value, Secret));

        var result = await ShareItemAsync(item, RecipientEmail, null);

        AssertRefused(result, DataItemErrors.NotFound);
    }

    // --- AC4 (S2): the recipient's clearance must be on the item's policy ---

    [Fact]
    public async Task ShareDataItem_ClassifiedRecipientClearedOnAnotherPolicyOnly_ReturnsInvalidRecipient()
    {
        var (item, organizationId) = SeedClassified();
        _memberships.Seed(Membership.AddMember(_owner.Id, organizationId));
        _clearances.Stored.Add(Clearance.Grant(ClearanceName, _recipient.Id, Guid.NewGuid(), Secret));

        var result = await ShareItemAsync(item, RecipientEmail, null);

        AssertRefused(result, ShareErrors.InvalidRecipient);
    }

    // --- AC7 (S4): the boundary at now ---

    [Fact]
    public async Task ShareDataItem_ExpiresAtEqualToNow_ReturnsExpiryNotAfterSharedAt()
    {
        var item = SeedPersonal();

        var result = await ShareItemAsync(item, RecipientEmail, Now);

        AssertRefused(result, ShareErrors.ExpiryNotAfterSharedAt);
    }

    [Fact]
    public async Task ShareDataItem_ExpiresAtOneTickAfterNow_StoresTheShare()
    {
        var item = SeedPersonal();

        var result = await ShareItemAsync(item, RecipientEmail, Now + OneTick);

        Assert.True(result.IsSuccess);
    }

    // --- AC10: the organization is recorded even when S1 refuses the owner ---

    [Fact]
    public async Task ShareDataItem_ClassifiedRejected_StillSetsPolicyOrganizationInAuditScope()
    {
        var (item, organizationId) = SeedClassified();

        var result = await ShareItemAsync(item, RecipientEmail, null);

        Assert.Equal(DataItemErrors.NotFound, result.Error);
        Assert.Equal(organizationId, _auditScope.OrganizationId);
    }

    // --- AC11: RevokedAt = the TimeProvider's now, in one commit ---

    [Fact]
    public async Task RevokeShare_OwnerRevokesActiveShare_SetsRevokedAtToNowAndCommitsOnce()
    {
        var item = SeedPersonal();
        var share = SeedActiveShare(item);
        _clock.Advance(OneDay);

        var result = await RevokeAsync(item.Id, share.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal((DateTime?)(Start + OneDay).UtcDateTime, share.RevokedAt);
        Assert.Equal(1, _unitOfWork.SaveChangesCalls);
    }

    // --- AC12 (S1): a classified item whose policy no longer exists ---

    [Fact]
    public async Task RevokeShare_ClassifiedPolicyGone_ReturnsShareNotFoundAndCommitsNothing()
    {
        var item = CreateClassified(Guid.NewGuid());
        _dataItems.Stored.Add(item);
        var share = SeedActiveShare(item);

        var result = await RevokeAsync(item.Id, share.Id);

        Assert.Equal(ShareErrors.NotFound, result.Error);
        Assert.Null(share.RevokedAt);
        Assert.Empty(_shares.Updated);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    // --- helpers ---

    private Task<Result<Guid>> ShareItemAsync(DataItem item, string recipientEmail, DateTime? expiresAt) =>
        new ShareDataItemHandler(_dataItems, _policies, _memberships, _users, _clearances, _shares, _unitOfWork, _auditScope, _clock)
            .Handle(new ShareDataItemCommand(item.Id, _owner.Id, recipientEmail, expiresAt), default);

    private Task<Result<Guid>> RevokeAsync(Guid dataItemId, Guid shareId) =>
        new RevokeShareHandler(_dataItems, _policies, _memberships, _shares, _unitOfWork, _auditScope, _clock)
            .Handle(new RevokeShareCommand(dataItemId, shareId, _owner.Id), default);

    private DataItem SeedPersonal()
    {
        var item = DataItem.CreatePersonal(FileName, 1, Content, _owner.Id);
        _dataItems.Stored.Add(item);
        return item;
    }

    // A Confidential item under a policy of a new organization; the owner is not a member yet
    private (DataItem Item, Guid OrganizationId) SeedClassified()
    {
        var organizationId = Guid.NewGuid();
        var policy = _policies.Seed(PolicyName, organizationId);
        var item = CreateClassified(policy.Id);
        _dataItems.Stored.Add(item);
        return (item, organizationId);
    }

    private DataItem CreateClassified(Guid policyId) =>
        DataItem.CreateClassified(
            FileName, 1, Content, _owner.Id, policyId, Confidential,
            [Clearance.Grant(ClearanceName, _owner.Id, policyId, Secret)]).Value;

    private Share SeedActiveShare(DataItem item) =>
        _shares.Seed(Share.Create(item.Id, _recipient.Id, _owner.Id, Now - OneDay, null).Value);

    private void AssertRefused(Result<Guid> result, Error expected)
    {
        Assert.Equal(expected, result.Error);
        Assert.Empty(_shares.Added);
        Assert.Equal(0, _unitOfWork.SaveChangesCalls);
    }

    // Shares in memory, with the port's semantics: HasActiveAsync applies Share.IsActiveAt (S3, S5)
    private sealed class FakeShareRepository : IShareRepository
    {
        private readonly List<Share> _stored = [];

        public List<Share> Added { get; } = [];

        public List<Share> Updated { get; } = [];

        public Share Seed(Share share)
        {
            _stored.Add(share);
            return share;
        }

        public Task<Share?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(_stored.SingleOrDefault(s => s.Id == id));

        public Task<bool> HasActiveAsync(Guid dataItemId, Guid recipientUserId, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(_stored.Any(s => s.DataItemId == dataItemId && s.RecipientUserId == recipientUserId && s.IsActiveAt(now)));

        public void Add(Share share) => Added.Add(share);

        public Task UpdateAsync(Share share, CancellationToken cancellationToken)
        {
            Updated.Add(share);
            return Task.CompletedTask;
        }

        public Task RevokeAllForDataItemAsync(Guid dataItemId, DateTime revokedAt, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RemoveAllForUserAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
