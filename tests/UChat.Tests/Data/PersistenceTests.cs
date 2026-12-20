using Microsoft.Data.Sqlite;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class PersistenceTests
{
    private const string AliceName = "persist_alice";
    private const string BobName = "persist_bob";
    private const string AliceEmail = "persist_alice@example.test";
    private const string BobEmail = "persist_bob@example.test";
    private const string Marker = "persistence-check";

    private const string EditAliceName = "persist_edit_alice";
    private const string EditBobName = "persist_edit_bob";
    private const string EditAliceEmail = "persist_edit_alice@example.test";
    private const string EditBobEmail = "persist_edit_bob@example.test";
    private const string EditedMarker = "persistence-edited";
    private const string DeletedMarker = "persistence-deleted";

    [Fact]
    public async Task AccountsAndMessages_PersistAfterClearingPoolsAndReinitializing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_persist_", ct);

        var seedRepo = scope.Repository;
        var alice = TestData.MakeAccount(AliceName, AliceEmail);
        var bob = TestData.MakeAccount(BobName, BobEmail);
        Assert.True(await seedRepo.TryCreateAccountAsync(alice, ct));
        Assert.True(await seedRepo.TryCreateAccountAsync(bob, ct));
        Assert.NotNull(await seedRepo.AddMessageAsync(alice.Id, bob.Id, Marker, ct));

        var editAlice = TestData.MakeAccount(EditAliceName, EditAliceEmail);
        var editBob = TestData.MakeAccount(EditBobName, EditBobEmail);
        Assert.True(await seedRepo.TryCreateAccountAsync(editAlice, ct));
        Assert.True(await seedRepo.TryCreateAccountAsync(editBob, ct));

        var toEdit = await seedRepo.AddMessageAsync(editAlice.Id, editBob.Id, "before-edit", ct);
        Assert.NotNull(toEdit);
        await Task.Delay(50, ct);
        var edited = await seedRepo.EditMessageAsync(toEdit.Id, EditedMarker, editAlice.Id, ct);
        Assert.NotNull(edited);
        Assert.True(edited.IsEdited);
        Assert.NotNull(edited.EditedAt);

        var toDelete = await seedRepo.AddMessageAsync(editAlice.Id, editBob.Id, DeletedMarker, ct);
        Assert.NotNull(toDelete);
        Assert.True(await seedRepo.DeleteMessageAsync(toDelete.Id, editAlice.Id, ct));

        SqliteConnection.ClearAllPools();

        var verifyRepo = new SqliteChatRepository();
        await verifyRepo.InitializeAsync(ct);

        var reloadedAlice = await verifyRepo.FindAccountByNameAsync(AliceName, ct);
        var reloadedBob = await verifyRepo.FindAccountByNameAsync(BobName, ct);
        Assert.NotNull(reloadedAlice);
        Assert.NotNull(reloadedBob);
        Assert.Equal(AliceEmail, reloadedAlice.Email);
        Assert.Equal(BobEmail, reloadedBob.Email);
        Assert.Equal("hash-" + AliceName, reloadedAlice.Password.Hash);
        Assert.Equal("salt-" + AliceName, reloadedAlice.Password.Salt);
        Assert.Equal("hash-" + BobName, reloadedBob.Password.Hash);
        Assert.Equal("salt-" + BobName, reloadedBob.Password.Salt);
        Assert.Equal(TimeSpan.Zero, reloadedAlice.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, reloadedBob.CreatedAt.Offset);

        var byId = await verifyRepo.FindAccountByIdAsync(reloadedAlice.Id, ct);
        Assert.NotNull(byId);
        Assert.Equal(AliceName, byId.Username);
        var byEmail = await verifyRepo.FindAccountByEmailAsync(AliceEmail, ct);
        Assert.NotNull(byEmail);
        Assert.Equal(reloadedAlice.Id, byEmail.Id);

        var conv = await verifyRepo.GetConversationAsync(reloadedAlice.Id, reloadedBob.Id, ct);
        var single = Assert.Single(conv);
        Assert.Equal(Marker, single.Text);
        Assert.Equal(reloadedAlice.Id, single.From);
        Assert.Equal(reloadedBob.Id, single.To);
        Assert.Equal(TimeSpan.Zero, single.SentAt.Offset);

        var reloadedEditAlice = await verifyRepo.FindAccountByNameAsync(EditAliceName, ct);
        var reloadedEditBob = await verifyRepo.FindAccountByNameAsync(EditBobName, ct);
        Assert.NotNull(reloadedEditAlice);
        Assert.NotNull(reloadedEditBob);

        var editConv = await verifyRepo.GetConversationAsync(reloadedEditAlice.Id, reloadedEditBob.Id, ct);
        var persistedEdit = Assert.Single(editConv, m => m.Text == EditedMarker);
        Assert.True(persistedEdit.IsEdited);
        Assert.NotNull(persistedEdit.EditedAt);
        Assert.True(persistedEdit.EditedAt >= persistedEdit.SentAt);
        Assert.Equal(TimeSpan.Zero, persistedEdit.SentAt.Offset);
        Assert.Equal(TimeSpan.Zero, persistedEdit.EditedAt?.Offset);
        Assert.DoesNotContain(editConv, m => m.Text == DeletedMarker);
    }

    [Fact]
    public async Task ContactsPinnedUsersRoomsAndSearch_PersistAfterClearingPoolsAndReinitializing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_persist_w3_", ct);

        var seedRepo = scope.Repository;
        var alice = TestData.MakeAccount("pw3_alice", "pw3_alice@example.test");
        var bob = TestData.MakeAccount("pw3_bob", "pw3_bob@example.test");
        var carol = TestData.MakeAccount("pw3_carol", "");
        foreach (var account in new[] { alice, bob, carol })
            Assert.True(await seedRepo.TryCreateAccountAsync(account, ct));

        Assert.True(await seedRepo.AddContactAsync(alice.Id, carol.Id, ct));
        Assert.True(await seedRepo.AddContactAsync(alice.Id, bob.Id, ct));
        Assert.True(await seedRepo.SetPinnedUsersAsync(alice.Id, [carol.Id, bob.Id], ct));

        var publicRoom = await seedRepo.CreateRoomAsync(alice.Id, "general", "Public chat", true, ct);
        var privateRoom = await seedRepo.CreateRoomAsync(alice.Id, "secret", "Team only", false, ct);
        Assert.NotNull(publicRoom);
        Assert.NotNull(privateRoom);
        Assert.True(await seedRepo.JoinRoomAsync(publicRoom.Id, bob.Id, ct));
        Assert.True(await seedRepo.AddRoomMemberAsync(privateRoom.Id, carol.Id, ct));

        var file = await TestData.UploadAsync(alice.Id, "room payload", ct, "doc.txt", "text/plain");
        var roomMsg = await seedRepo.AddRoomMessageAsync(alice.Id, privateRoom.Id, "findable room note", [file.Id], ct);
        Assert.NotNull(roomMsg);
        Assert.NotNull(await seedRepo.ToggleReactionAsync(roomMsg.Id, carol.Id, "👍", ct));

        SqliteConnection.ClearAllPools();

        var verifyRepo = new SqliteChatRepository();
        await verifyRepo.InitializeAsync(ct);

        Assert.Equal([bob.Id, carol.Id], (await verifyRepo.GetContactsAsync(alice.Id, ct)).Select(u => u.Id));
        Assert.Equal([carol.Id, bob.Id], (await verifyRepo.GetPinnedUsersAsync(alice.Id, ct)).Select(u => u.Id));

        var reloadedPrivate = await verifyRepo.GetRoomAsync(privateRoom.Id, ct);
        Assert.NotNull(reloadedPrivate);
        Assert.Equal("secret", reloadedPrivate.Name);
        Assert.Equal("Team only", reloadedPrivate.Description);
        Assert.False(reloadedPrivate.IsPublic);
        Assert.Equal(TimeSpan.Zero, reloadedPrivate.CreatedAt.Offset);
        Assert.Equal([alice.Id, carol.Id], reloadedPrivate.Members.Select(m => m.Id));

        Assert.Equal([publicRoom.Id], (await verifyRepo.GetRoomsAsync(bob.Id, ct)).Select(r => r.Id));
        Assert.Equal([publicRoom.Id, privateRoom.Id], (await verifyRepo.GetRoomsAsync(carol.Id, ct)).Select(r => r.Id));

        var reloadedMsg = Assert.Single(await verifyRepo.GetRoomMessagesAsync(privateRoom.Id, carol.Id, ct));
        Assert.Equal(roomMsg.Id, reloadedMsg.Id);
        Assert.Equal(privateRoom.Id, reloadedMsg.RoomId);
        Assert.Equal([file], reloadedMsg.Attachments);
        Assert.Equal([carol.Username], Assert.Single(reloadedMsg.Reactions!).Usernames);

        Assert.Equal([roomMsg.Id], (await verifyRepo.SearchMessagesAsync(carol.Id, "findable", cancellationToken: ct)).Select(m => m.Id));
        Assert.Empty(await verifyRepo.SearchMessagesAsync(bob.Id, "findable", cancellationToken: ct));
    }
}