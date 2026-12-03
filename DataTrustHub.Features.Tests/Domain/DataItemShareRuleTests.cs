using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using Xunit;

namespace DataTrustHub.Features.Tests.Domain;

// #3 (ADR-0015, S1) on the entity, without HTTP or a database: only the owner shares a data item or revokes its
// shares, never once it is deleted; a classified item's owner only while a member (any role) of the organization
// of the item's policy. The requester's membership in that organization is null when they are not a member or
// the policy no longer exists
public class DataItemShareRuleTests
{
    private const string FileName = "r.txt";
    private const string Content = "eA==";
    private const string ClearanceName = "c";

    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid OtherUser = Guid.NewGuid();
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();
    private static readonly ClassificationLevel Confidential = ClassificationLevel.FindStandard(2)!;
    private static readonly ClassificationLevel Secret = ClassificationLevel.FindStandard(3)!;

    public static TheoryData<string> MembershipRoles => new()
    {
        MembershipRole.Member.Name, MembershipRole.Guest.Name, MembershipRole.OrgAdmin.Name
    };

    // --- personal items ---

    [Fact]
    public void IsShareableBy_PersonalItemOwner_ReturnsTrue()
    {
        Assert.True(Personal().IsShareableBy(Owner, requesterMembership: null));
    }

    [Fact]
    public void IsShareableBy_PersonalItemOtherUser_ReturnsFalse()
    {
        Assert.False(Personal().IsShareableBy(OtherUser, requesterMembership: null));
    }

    [Fact]
    public void IsShareableBy_PersonalItemDeleted_ReturnsFalseForTheOwner()
    {
        var item = Personal();
        item.MarkDeleted(Owner, DeletionRights.WithoutOrganization);

        Assert.False(item.IsShareableBy(Owner, requesterMembership: null));
    }

    // --- classified items ---

    [Theory]
    [MemberData(nameof(MembershipRoles))]
    public void IsShareableBy_ClassifiedItemOwnerWithAnyMembershipRole_ReturnsTrue(string roleName)
    {
        var membership = MembershipWithRole(Owner, roleName);

        Assert.True(Classified().IsShareableBy(Owner, membership));
    }

    [Fact]
    public void IsShareableBy_ClassifiedItemOwnerWithoutMembership_ReturnsFalse()
    {
        Assert.False(Classified().IsShareableBy(Owner, requesterMembership: null));
    }

    [Fact]
    public void IsShareableBy_ClassifiedItemOrgAdminWhoIsNotOwner_ReturnsFalse()
    {
        var membership = Membership.AppointOrgAdmin(OtherUser, OrganizationId);

        Assert.False(Classified().IsShareableBy(OtherUser, membership));
    }

    [Fact]
    public void IsShareableBy_ClassifiedItemDeleted_ReturnsFalseForTheOwnerWhoIsMember()
    {
        var item = Classified();
        var membership = Membership.AddMember(Owner, OrganizationId);
        item.MarkDeleted(Owner, DeletionRights.InOrganization(membership));

        Assert.False(item.IsShareableBy(Owner, membership));
    }

    // --- helpers ---

    private static DataItem Personal() => DataItem.CreatePersonal(FileName, 1, Content, Owner);

    private static DataItem Classified() =>
        DataItem.CreateClassified(
            FileName, 1, Content, Owner, PolicyId, Confidential, [Clearance.Grant(ClearanceName, Owner, PolicyId, Secret)]).Value;

    private static Membership MembershipWithRole(Guid userId, string roleName)
    {
        if (roleName == MembershipRole.OrgAdmin.Name) return Membership.AppointOrgAdmin(userId, OrganizationId);
        if (roleName == MembershipRole.Guest.Name) return Membership.AddGuest(userId, OrganizationId);
        return Membership.AddMember(userId, OrganizationId);
    }
}
