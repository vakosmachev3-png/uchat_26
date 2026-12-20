using UChat.Security;
using Xunit;

namespace UChat.Tests.Security;

public sealed class RoomAccessPolicyTests
{
    private readonly RoomAccessPolicy _policy = new();

    [Fact]
    public void Member_IsAllowedToReadSendAndSearch()
    {
        Guid memberId = Guid.NewGuid();
        Guid[] members = [memberId, Guid.NewGuid()];

        Assert.True(_policy.CanRead(memberId, members).IsAllowed);
        Assert.True(_policy.CanSend(memberId, members).IsAllowed);
        Assert.True(_policy.CanSearch(memberId, members).IsAllowed);
    }

    [Theory]
    [InlineData(RoomAccessAction.Read)]
    [InlineData(RoomAccessAction.Send)]
    [InlineData(RoomAccessAction.Search)]
    [InlineData(RoomAccessAction.Invite)]
    public void NonMember_IsDeniedForAllRoomActions(RoomAccessAction action)
    {
        Guid outsiderId = Guid.NewGuid();
        Guid[] members = [Guid.NewGuid(), Guid.NewGuid()];

        RoomAccessDecision decision = _policy.CanAccessRoom(outsiderId, action, members);

        Assert.False(decision.IsAllowed);
        Assert.Contains("not a member", decision.DenialReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EmptyRequesterId_IsDenied()
    {
        Guid[] members = [Guid.Empty, Guid.NewGuid()];

        Assert.False(_policy.CanRead(Guid.Empty, members).IsAllowed);
        Assert.False(_policy.CanSend(Guid.Empty, members).IsAllowed);
        Assert.False(_policy.CanSearch(Guid.Empty, members).IsAllowed);
    }

    [Fact]
    public void CanInviteMembers_AllowsMemberInvitingContacts()
    {
        Guid requesterId = Guid.NewGuid();
        Guid contactA = Guid.NewGuid();
        Guid contactB = Guid.NewGuid();

        RoomAccessDecision decision = _policy.CanInviteMembers(
            requesterId,
            roomMemberIds: [requesterId],
            requesterContactIds: [contactA, contactB, Guid.NewGuid()],
            invitedUserIds: [contactA, contactB]);

        Assert.True(decision.IsAllowed);
        Assert.Null(decision.DenialReason);
    }

    [Fact]
    public void CanInviteMembers_BlocksNonMemberRequester()
    {
        Guid outsiderId = Guid.NewGuid();
        Guid contactId = Guid.NewGuid();

        RoomAccessDecision decision = _policy.CanInviteMembers(
            outsiderId,
            roomMemberIds: [Guid.NewGuid()],
            requesterContactIds: [contactId],
            invitedUserIds: [contactId]);

        Assert.False(decision.IsAllowed);
        Assert.Contains("not a member", decision.DenialReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CanInviteMembers_BlocksNonContactInviteEvenWhenMixedWithValidContacts()
    {
        Guid requesterId = Guid.NewGuid();
        Guid validContact = Guid.NewGuid();
        Guid stranger = Guid.NewGuid();

        RoomAccessDecision decision = _policy.CanInviteMembers(
            requesterId,
            roomMemberIds: [requesterId],
            requesterContactIds: [validContact],
            invitedUserIds: [validContact, stranger]);

        Assert.False(decision.IsAllowed);
        Assert.Contains("contacts", decision.DenialReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CanInviteMembers_BlocksSelfInviteAndEmptyInviteList()
    {
        Guid requesterId = Guid.NewGuid();

        RoomAccessDecision selfInvite = _policy.CanInviteMembers(
            requesterId,
            roomMemberIds: [requesterId],
            requesterContactIds: [requesterId],
            invitedUserIds: [requesterId]);

        RoomAccessDecision emptyInvite = _policy.CanInviteMembers(
            requesterId,
            roomMemberIds: [requesterId],
            requesterContactIds: [Guid.NewGuid()],
            invitedUserIds: []);

        Assert.False(selfInvite.IsAllowed);
        Assert.False(emptyInvite.IsAllowed);
    }
}