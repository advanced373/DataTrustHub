using DataTrustHub.Domain.Access;
using Xunit;

namespace DataTrustHub.Features.Tests.Domain;

// #216 (ADR-0032): the access decision alone, without a database. It permits or denies a read by the read rule
// D3'' and gives exactly one denial reason; the time comes from the request only
public class AccessDecisionPointTests
{
    private const string ItemDeletedCode = "Access.ItemDeleted";
    private const string NoClearanceCode = "Access.NoClearance";
    private const string LevelTooLowCode = "Access.LevelTooLow";
    private const string NotOwnerOrRecipientCode = "Access.NotOwnerOrRecipient";
    private const int Internal = 1;
    private const int Confidential = 2;
    private const int Secret = 3;

    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();
    private static readonly Guid OtherPolicyId = Guid.NewGuid();

    private static readonly AccessResource Personal = new(OwnerId, null, null, IsDeleted: false);
    private static readonly AccessResource Classified = new(OwnerId, PolicyId, Confidential, IsDeleted: false);

    // --- Personal ---

    [Fact]
    public void Decide_PersonalByItsOwner_Permits() => AssertPermitted(Decide(OwnerId, Personal));

    [Fact]
    public void Decide_PersonalByAnotherUser_DeniesNotOwnerOrRecipient() =>
        AssertDenied(NotOwnerOrRecipientCode, Decide(OtherUserId, Personal));

    [Fact]
    public void Decide_PersonalWithAShareWithoutExpiry_Permits() =>
        AssertPermitted(Decide(OtherUserId, Personal, shares: [new AccessShare(null)]));

    [Fact]
    public void Decide_PersonalWithAShareOneTickBeforeItsExpiry_Permits() =>
        AssertPermitted(Decide(OtherUserId, Personal, shares: [new AccessShare(Now + OneTick)]));

    [Fact]
    public void Decide_PersonalWithAShareExactlyAtItsExpiry_DeniesNotOwnerOrRecipient() =>
        AssertDenied(NotOwnerOrRecipientCode, Decide(OtherUserId, Personal, shares: [new AccessShare(Now)]));

    [Fact]
    public void Decide_PersonalWithAnExpiredAndAnActiveShare_Permits() =>
        AssertPermitted(Decide(
            OtherUserId, Personal, shares: [new AccessShare(Now - OneTick), new AccessShare(Now + OneTick)]));

    [Fact]
    public void Decide_PersonalByAHolderOfAClearance_DeniesNotOwnerOrRecipient() =>
        AssertDenied(NotOwnerOrRecipientCode, Decide(OtherUserId, Personal, [new AccessClearance(PolicyId, Secret)]));

    // --- Classified ---

    [Theory]
    [InlineData(Confidential)]
    [InlineData(Secret)]
    public void Decide_ClassifiedWithAClearanceAtOrAboveTheLevel_Permits(int priority) =>
        AssertPermitted(Decide(OtherUserId, Classified, [new AccessClearance(PolicyId, priority)]));

    [Fact]
    public void Decide_ClassifiedWithAClearanceBelowTheLevel_DeniesLevelTooLow() =>
        AssertDenied(LevelTooLowCode, Decide(OtherUserId, Classified, [new AccessClearance(PolicyId, Internal)]));

    [Fact]
    public void Decide_ClassifiedWithoutClearance_DeniesNoClearance() =>
        AssertDenied(NoClearanceCode, Decide(OtherUserId, Classified));

    [Fact]
    public void Decide_ClassifiedWithAClearanceOnAnotherPolicyOnly_DeniesNoClearance() =>
        AssertDenied(NoClearanceCode, Decide(OtherUserId, Classified, [new AccessClearance(OtherPolicyId, Secret)]));

    // A high clearance elsewhere neither permits nor hides that the one on this policy is too low
    [Fact]
    public void Decide_ClassifiedBelowTheLevelButHighOnAnotherPolicy_DeniesLevelTooLow() =>
        AssertDenied(LevelTooLowCode, Decide(
            OtherUserId, Classified, [new AccessClearance(OtherPolicyId, Secret), new AccessClearance(PolicyId, Internal)]));

    [Fact]
    public void Decide_ClassifiedByItsOwnerWithoutClearance_DeniesNoClearance() =>
        AssertDenied(NoClearanceCode, Decide(OwnerId, Classified));

    [Fact]
    public void Decide_ClassifiedWithAnActiveShareOnly_DeniesNoClearance() =>
        AssertDenied(NoClearanceCode, Decide(OtherUserId, Classified, shares: [new AccessShare(null)]));

    // Incomplete attributes never permit (fail closed)
    [Fact]
    public void Decide_ClassifiedWithoutAPriority_Denies()
    {
        var decision = Decide(
            OtherUserId, Classified with { ClassificationPriority = null }, [new AccessClearance(PolicyId, Secret)]);

        Assert.False(decision.IsPermitted);
    }

    // --- Deleted wins over every other reason, and over every right ---

    [Fact]
    public void Decide_DeletedPersonalByItsOwner_DeniesItemDeleted() =>
        AssertDenied(ItemDeletedCode, Decide(OwnerId, Personal with { IsDeleted = true }));

    [Fact]
    public void Decide_DeletedPersonalByAnotherUser_DeniesItemDeleted() =>
        AssertDenied(ItemDeletedCode, Decide(OtherUserId, Personal with { IsDeleted = true }));

    [Fact]
    public void Decide_DeletedClassifiedWithAClearance_DeniesItemDeleted() =>
        AssertDenied(ItemDeletedCode, Decide(
            OtherUserId, Classified with { IsDeleted = true }, [new AccessClearance(PolicyId, Secret)]));

    [Fact]
    public void Decide_DeletedClassifiedWithoutClearance_DeniesItemDeleted() =>
        AssertDenied(ItemDeletedCode, Decide(OtherUserId, Classified with { IsDeleted = true }));

    [Fact]
    public void Decide_DeletedClassifiedWithAClearanceBelowTheLevel_DeniesItemDeleted() =>
        AssertDenied(ItemDeletedCode, Decide(
            OtherUserId, Classified with { IsDeleted = true }, [new AccessClearance(PolicyId, Internal)]));

    // --- Pure: the time of the request decides, not the machine's clock ---

    // One expiry already past by the machine's clock, one far in its future
    [Theory]
    [InlineData(2000, 1990, true)]
    [InlineData(2000, 2010, false)]
    [InlineData(2500, 2490, true)]
    [InlineData(2500, 2510, false)]
    public void Decide_ShareExpiry_IsComparedWithTheTimeOfTheRequest(int expiryYear, int requestYear, bool permitted)
    {
        var request = new AccessRequest(
            new AccessSubject(OtherUserId, [], [new AccessShare(StartOf(expiryYear))]),
            AccessAction.Read,
            Personal,
            new AccessContext(StartOf(requestYear)));

        Assert.Equal(permitted, AccessDecisionPoint.Decide(request).IsPermitted);
    }

    // An action the decision point does not know is never permitted
    [Fact]
    public void Decide_UnknownAction_ThrowsInsteadOfPermitting()
    {
        var request = new AccessRequest(
            new AccessSubject(OwnerId, [], []), (AccessAction)int.MaxValue, Personal, new AccessContext(Now));

        Assert.ThrowsAny<ArgumentException>(() => AccessDecisionPoint.Decide(request));
    }

    // --- helpers ---

    private static DateTime StartOf(int year) => new(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AccessDecision Decide(
        Guid userId, AccessResource resource, AccessClearance[]? clearances = null, AccessShare[]? shares = null) =>
        AccessDecisionPoint.Decide(new AccessRequest(
            new AccessSubject(userId, clearances ?? [], shares ?? []), AccessAction.Read, resource, new AccessContext(Now)));

    private static void AssertPermitted(AccessDecision decision) =>
        Assert.Equal((true, (string?)null), (decision.IsPermitted, decision.DenialReason));

    private static void AssertDenied(string reason, AccessDecision decision) =>
        Assert.Equal((false, (string?)reason), (decision.IsPermitted, decision.DenialReason));
}
