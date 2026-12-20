using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class StartupTests
{
    private const int SqliteConstraintError = 19;
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintTrigger = 1811;
    private const string InitialMigrationId = "20261219095849_InitialCreate";
    private const string Wave1MigrationId = "20261220064850_Uchat2.0_Wave1";
    private const string Wave1FixMigrationId = "20261220112439_Uchat2.0_Wave1_ReactionKeyAndAttachmentIndex";
    private const string Wave3MigrationId = "20261220151416_Uchat2.0_Wave3";
    private const string Wave3DescriptionMigrationId = "20261220155640_Uchat2.0_Wave3_RoomDescription";

    [Fact]
    public async Task InitializeAsync_CreatesNestedDirectoryAndDatabase()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = TempDbScope.CreateUninitialized("uchat_startup_");
        Assert.False(Directory.Exists(scope.RootPath));

        await scope.Repository.InitializeAsync(ct);

        Assert.True(Directory.Exists(scope.DataDirectory));
        Assert.True(File.Exists(scope.DbPath));
    }

    [Fact]
    public async Task InitializeAsync_SetsJournalModeToWal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";

        string? mode = (string?)await command.ExecuteScalarAsync(ct);

        Assert.Equal("wal", mode, ignoreCase: true);
    }

    [Fact]
    public async Task InitializeAsync_RecordsInitialMigrationInHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = $id;";
        command.Parameters.AddWithValue("$id", InitialMigrationId);

        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task InitializeAsync_RecordsAllMigrationsInHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;";

        var applied = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            applied.Add(reader.GetString(0));

        string[] expected =
        [
            InitialMigrationId, Wave1MigrationId, Wave1FixMigrationId,
            Wave3MigrationId, Wave3DescriptionMigrationId
        ];
        Assert.Equal(expected, applied);
    }

    [Fact]
    public async Task InitializeAsync_CreatesUsersAndMessagesTables()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Users', 'Messages');";

        Assert.Equal(2, Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task UsersTable_HasExpectedColumnsAndNoPhoneNumber()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var columns = await GetTableColumnsAsync(scope, "Users", ct);

        string[] expected = ["Id", "Username", "PasswordHash", "PasswordSalt", "Email", "CreatedAt"];
        foreach (string col in expected)
            Assert.Contains(col, columns);

        Assert.DoesNotContain("PhoneNumber", columns);
    }

    [Fact]
    public async Task UsersTable_HasProfileColumns()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var columns = await GetTableColumnsAsync(scope, "Users", ct);

        string[] expected = ["DisplayName", "Bio", "AvatarColor", "AvatarUrl"];
        foreach (string col in expected)
            Assert.Contains(col, columns);

        Assert.DoesNotContain("AvatarData", columns);
    }

    [Fact]
    public async Task MessagesTable_HasExpectedColumns()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var columns = await GetTableColumnsAsync(scope, "Messages", ct);

        string[] expected = ["Id", "SenderId", "RecipientId", "Content", "SentAt", "IsEdited", "EditedAt"];
        foreach (string col in expected)
            Assert.Contains(col, columns);
    }

    [Fact]
    public async Task MessagesTable_HasNullableContentAndTargets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var info = await GetTableInfoAsync(scope, "Messages", ct);

        Assert.False(info["Content"]);
        Assert.False(info["RecipientId"]);
        Assert.False(info["RoomId"]);
        Assert.DoesNotContain("AttachmentUrl", info.Keys);
    }

    [Fact]
    public async Task AttachmentsTable_HasExpectedColumnsAndNullableMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var info = await GetTableInfoAsync(scope, "Attachments", ct);

        string[] required = ["Id", "UploaderId", "FileName", "ContentType", "SizeBytes", "CreatedAt"];
        foreach (string col in required)
            Assert.True(info[col], $"Nullable column: {col}");

        Assert.False(info["MessageId"]);
    }

    [Fact]
    public async Task MessageReactionsTable_HasOnlyCompositeKeyColumns()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var columns = await GetTableColumnsAsync(scope, "MessageReactions", ct);

        Assert.Equal(3, columns.Count);
        Assert.Contains("MessageId", columns);
        Assert.Contains("UserId", columns);
        Assert.Contains("Emoji", columns);
        Assert.DoesNotContain("Id", columns);
        Assert.DoesNotContain("SenderId", columns);
    }

    [Fact]
    public async Task Schema_HasRequiredIndexesAndPartialUniqueEmailFilter()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name, sql FROM sqlite_master " +
            "WHERE type = 'index' AND tbl_name IN ('Users', 'Messages') AND sql IS NOT NULL;";

        var indexes = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            indexes[reader.GetString(0)] = reader.GetString(1);

        string[] required =
        [
            "IX_Users_Username",
            "IX_Users_Email",
            "IX_Messages_SenderId",
            "IX_Messages_RecipientId",
            "IX_Messages_SentAt"
        ];
        foreach (string indexName in required)
            Assert.True(indexes.ContainsKey(indexName), $"Missing index: {indexName}");

        Assert.Contains("UNIQUE", indexes["IX_Users_Username"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UNIQUE", indexes["IX_Users_Email"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<> ''", indexes["IX_Users_Email"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Schema_HasCurrentIndexesAndNoLegacyOnes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name, sql FROM sqlite_master " +
            "WHERE type = 'index' AND tbl_name IN ('Messages', 'MessageReactions', 'Attachments') AND sql IS NOT NULL;";

        var indexes = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            indexes[reader.GetString(0)] = reader.GetString(1);

        Assert.True(indexes.ContainsKey("IX_Messages_RoomId"));
        Assert.True(indexes.ContainsKey("IX_Attachments_MessageId"));
        Assert.True(indexes.ContainsKey("IX_Attachments_UploaderId"));
        Assert.DoesNotContain("IX_Messages_AttachmentUrl", indexes.Keys);
        Assert.True(indexes.ContainsKey("IX_MessageReactions_UserId"));
        Assert.DoesNotContain("IX_MessageReactions_MessageId", indexes.Keys);
        Assert.DoesNotContain("IX_MessageReactions_SenderId", indexes.Keys);
    }

    [Fact]
    public async Task UsersTable_DefinesExpectedCheckConstraints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'Users';";

        string? sql = (string?)await command.ExecuteScalarAsync(ct);

        Assert.NotNull(sql);
        Assert.Contains("CK_Users_Usernames_Format", sql, StringComparison.Ordinal);
        Assert.Contains("CK_Users_Email_Format", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wave3Tables_ExistWithExpectedIndexes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);

        await using (var tableCmd = connection.CreateCommand())
        {
            tableCmd.CommandText =
                "SELECT name FROM sqlite_master " +
                "WHERE type = 'table' AND name IN ('Attachments', 'Contacts', 'PinnedUsers', 'Rooms', 'RoomMembers') " +
                "ORDER BY name;";
            var tables = new List<string>();
            await using var reader = await tableCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                tables.Add(reader.GetString(0));

            Assert.Equal(["Attachments", "Contacts", "PinnedUsers", "RoomMembers", "Rooms"], tables);
        }

        await using (var indexCmd = connection.CreateCommand())
        {
            indexCmd.CommandText =
                "SELECT name FROM sqlite_master " +
                "WHERE type = 'index' AND tbl_name IN ('Contacts', 'PinnedUsers', 'RoomMembers', 'Rooms') AND sql IS NOT NULL;";
            var indexes = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await indexCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                indexes.Add(reader.GetString(0));

            Assert.Contains("IX_Contacts_ContactUserId", indexes);
            Assert.Contains("IX_PinnedUsers_PinnedUserId", indexes);
            Assert.Contains("IX_RoomMembers_UserId", indexes);
            Assert.Contains("IX_Rooms_OwnerId", indexes);
        }
    }

    [Fact]
    public async Task RoomsTable_HasOptionalDescriptionAndEnforcesNameConstraint()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var info = await GetTableInfoAsync(scope, "Rooms", ct);

        Assert.True(info["Name"]);
        Assert.False(info["Description"]);

        var owner = TestData.MakeAccount("rm_own_" + TestData.Suffix());
        Assert.True(await scope.Repository.TryCreateAccountAsync(owner, ct));
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        await InsertRawRoomAsync(connection, owner.Id, "x", ct);
        await InsertRawRoomAsync(connection, owner.Id, new string('a', 64), ct);

        foreach (string badName in new[] { "", "   ", new string('a', 65) })
        {
            var ex = await Assert.ThrowsAsync<SqliteException>(() => InsertRawRoomAsync(connection, owner.Id, badName, ct));
            Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
        }
    }

    [Fact]
    public async Task DeleteUser_CascadesToContactsPinnedUsersAndRoomMembers_RestrictsRoomOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var owner = TestData.MakeAccount("own_" + s);
        var member = TestData.MakeAccount("mem_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(owner, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(member, ct));

        var room = await scope.Repository.CreateRoomAsync(owner.Id, "team", null, false, ct);
        Assert.NotNull(room);
        Assert.True(await scope.Repository.AddRoomMemberAsync(room.Id, member.Id, ct));
        Assert.True(await scope.Repository.AddContactAsync(owner.Id, member.Id, ct));
        Assert.True(await scope.Repository.AddContactAsync(member.Id, owner.Id, ct));
        Assert.True(await scope.Repository.SetPinnedUsersAsync(owner.Id, [member.Id], ct));
        Assert.True(await scope.Repository.SetPinnedUsersAsync(member.Id, [owner.Id], ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        var ownerEx = await Assert.ThrowsAsync<SqliteException>(() => DeleteUserRawAsync(connection, owner.Id, ct));
        Assert.Equal(SqliteConstraintTrigger, ownerEx.SqliteExtendedErrorCode);

        Assert.Equal(1, await DeleteUserRawAsync(connection, member.Id, ct));
        await using var countCmd = connection.CreateCommand();
        countCmd.CommandText =
            "SELECT (SELECT COUNT(*) FROM Contacts) + (SELECT COUNT(*) FROM PinnedUsers) + " +
            "(SELECT COUNT(*) FROM RoomMembers WHERE UserId = $id);";
        countCmd.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(member.Id));
        Assert.Equal(0, Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task DeleteRoom_CascadesToRoomMembers_RestrictsMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var owner = TestData.MakeAccount("dr_own_" + s);
        var member = TestData.MakeAccount("dr_mem_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(owner, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(member, ct));

        var emptyRoom = await scope.Repository.CreateRoomAsync(owner.Id, "empty", null, true, ct);
        var busyRoom = await scope.Repository.CreateRoomAsync(owner.Id, "busy", null, true, ct);
        Assert.NotNull(emptyRoom);
        Assert.NotNull(busyRoom);
        Assert.True(await scope.Repository.JoinRoomAsync(emptyRoom.Id, member.Id, ct));
        Assert.NotNull(await scope.Repository.AddRoomMessageAsync(owner.Id, busyRoom.Id, "keep room", cancellationToken: ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        var busyEx = await Assert.ThrowsAsync<SqliteException>(() => DeleteRoomRawAsync(connection, busyRoom.Id, ct));
        Assert.Equal(SqliteConstraintTrigger, busyEx.SqliteExtendedErrorCode);

        Assert.Equal(1, await DeleteRoomRawAsync(connection, emptyRoom.Id, ct));
        await using var countCmd = connection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM RoomMembers WHERE RoomId = $id;";
        countCmd.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(emptyRoom.Id));
        Assert.Equal(0, Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task MigrateFromWave1_MovesLegacyAttachmentToAttachmentsTableAndReplacesAvatarData()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = TempDbScope.CreateUninitialized("uchat_wave3_mig_");

        var dbContextType = typeof(SqliteChatRepository).Assembly.GetType("UChat.Data.AppDbContext", throwOnError: true)!;
        await using (var db = (DbContext)Activator.CreateInstance(dbContextType)!)
        {
            await db.GetService<IMigrator>().MigrateAsync(Wave1FixMigrationId, ct);
        }

        Guid senderId = Guid.NewGuid();
        Guid recipientId = Guid.NewGuid();
        Guid messageId = Guid.NewGuid();
        Guid attachmentId = Guid.NewGuid();
        string legacyUrl = $"/uploads/{attachmentId:N}";
        long sentAt = DateTimeOffset.UtcNow.UtcTicks;

        await using (var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct))
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO Users (Id, Username, PasswordHash, PasswordSalt, Email, CreatedAt, AvatarData)
                VALUES ($s, 'legacy_s', 'h', 'salt', 's@example.test', $t, X'0102'),
                       ($r, 'legacy_r', 'h', 'salt', 'r@example.test', $t, NULL);
                INSERT INTO Messages (Id, SenderId, RecipientId, Content, SentAt, IsEdited,
                                      AttachmentUrl, AttachmentName, AttachmentContentType, AttachmentSizeBytes)
                VALUES ($m, $s, $r, 'legacy', $t, 0, $url, 'old.txt', 'text/plain', 42);
                """;
            cmd.Parameters.AddWithValue("$s", TempDbScope.ToSqliteGuid(senderId));
            cmd.Parameters.AddWithValue("$r", TempDbScope.ToSqliteGuid(recipientId));
            cmd.Parameters.AddWithValue("$m", TempDbScope.ToSqliteGuid(messageId));
            cmd.Parameters.AddWithValue("$t", sentAt);
            cmd.Parameters.AddWithValue("$url", legacyUrl);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await scope.Repository.InitializeAsync(ct);

        var userCols = await GetTableColumnsAsync(scope, "Users", ct);
        Assert.DoesNotContain("AvatarData", userCols);
        Assert.Contains("AvatarUrl", userCols);

        var msg = await scope.Repository.GetMessageAsync(messageId, ct);
        Assert.NotNull(msg);
        Assert.Null(msg.RoomId);
        Assert.Equal("legacy", msg.Text);
        var migrated = Assert.Single(msg.Attachments!);
        Assert.Equal(new StoredAttachment(attachmentId, "old.txt", "text/plain", 42), migrated);
    }

    [Fact]
    public async Task RollbackMigrations_WithData_PreservesDirectMessageFirstAttachmentAndReactions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_rollback_", ct);
        var alice = TestData.MakeAccount("rb_alice_" + TestData.Suffix());
        var bob = TestData.MakeAccount("rb_bob_" + TestData.Suffix());
        Assert.True(await scope.Repository.TryCreateAccountAsync(alice, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(bob, ct));

        var firstFile = await TestData.UploadAsync(alice.Id, "first", ct, "first.txt", "text/plain");
        await Task.Delay(15, ct);
        var secondFile = await TestData.UploadAsync(alice.Id, "second", ct, "second.txt", "text/plain");
        var direct = await scope.Repository.AddMessageAsync(alice.Id, bob.Id, "keep direct", [firstFile.Id, secondFile.Id], ct);
        Assert.NotNull(direct);
        Assert.NotNull(await scope.Repository.ToggleReactionAsync(direct.Id, bob.Id, "👍", ct));

        Assert.True(await scope.Repository.AddContactAsync(alice.Id, bob.Id, ct));
        Assert.True(await scope.Repository.SetPinnedUsersAsync(alice.Id, [bob.Id], ct));
        var room = await scope.Repository.CreateRoomAsync(alice.Id, "temp", "desc", true, ct);
        Assert.NotNull(room);
        var roomFile = await TestData.UploadAsync(alice.Id, "room", ct, "room.txt", "text/plain");
        var roomMsg = await scope.Repository.AddRoomMessageAsync(alice.Id, room.Id, "drop room msg", [roomFile.Id], ct);
        Assert.NotNull(roomMsg);
        Assert.NotNull(await scope.Repository.ToggleReactionAsync(roomMsg.Id, alice.Id, "🔥", ct));
        Assert.NotNull(await new AvatarStorage().SaveAsync(alice.Id, new MemoryStream([1, 2]), "image/png", ct));

        var dbContextType = typeof(SqliteChatRepository).Assembly.GetType("UChat.Data.AppDbContext", throwOnError: true)!;
        await using (var db = (DbContext)Activator.CreateInstance(dbContextType)!)
        {
            await db.GetService<IMigrator>().MigrateAsync(Wave1FixMigrationId, ct);
        }

        var userCols = await GetTableColumnsAsync(scope, "Users", ct);
        Assert.Contains("AvatarData", userCols);
        Assert.DoesNotContain("AvatarUrl", userCols);

        await using (var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct))
        {
            await using (var tableCmd = connection.CreateCommand())
            {
                tableCmd.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' " +
                    "AND name IN ('Attachments', 'Contacts', 'PinnedUsers', 'Rooms', 'RoomMembers');";
                Assert.Equal(0, Convert.ToInt32(await tableCmd.ExecuteScalarAsync(ct)));
            }

            await using (var msgCmd = connection.CreateCommand())
            {
                msgCmd.CommandText =
                    "SELECT Id, Content, AttachmentUrl, AttachmentName, AttachmentContentType, AttachmentSizeBytes FROM Messages;";
                await using var reader = await msgCmd.ExecuteReaderAsync(ct);
                Assert.True(await reader.ReadAsync(ct));
                Assert.Equal(TempDbScope.ToSqliteGuid(direct.Id), reader.GetString(0));
                Assert.Equal("keep direct", reader.GetString(1));
                Assert.Equal($"/uploads/{firstFile.Id:N}", reader.GetString(2));
                Assert.Equal("first.txt", reader.GetString(3));
                Assert.Equal("text/plain", reader.GetString(4));
                Assert.Equal(firstFile.SizeBytes, reader.GetInt64(5));
                Assert.False(await reader.ReadAsync(ct));
            }
        }

        await using (var db = (DbContext)Activator.CreateInstance(dbContextType)!)
        {
            await db.GetService<IMigrator>().MigrateAsync(Wave1MigrationId, ct);
        }

        await using (var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct))
        {
            await using var rxCmd = connection.CreateCommand();
            rxCmd.CommandText = "SELECT Id, MessageId, SenderId, Emoji FROM MessageReactions;";
            await using var reader = await rxCmd.ExecuteReaderAsync(ct);
            Assert.True(await reader.ReadAsync(ct));
            Assert.True(Guid.TryParse(reader.GetString(0), out _));
            Assert.Equal(TempDbScope.ToSqliteGuid(direct.Id), reader.GetString(1));
            Assert.Equal(TempDbScope.ToSqliteGuid(bob.Id), reader.GetString(2));
            Assert.Equal("👍", reader.GetString(3));
            Assert.False(await reader.ReadAsync(ct));
        }

        await scope.Repository.InitializeAsync(ct);
        var restored = await scope.Repository.GetMessageAsync(direct.Id, ct);
        Assert.NotNull(restored);
        Assert.Equal([firstFile], restored.Attachments);
        Assert.Equal([bob.Username], Assert.Single(restored.Reactions!).Usernames);
    }

    [Fact]
    public async Task DeleteUser_RestrictsAttachmentUploader()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var uploader = TestData.MakeAccount("att_up_" + TestData.Suffix());
        Assert.True(await scope.Repository.TryCreateAccountAsync(uploader, ct));
        await TestData.UploadAsync(uploader.Id, "draft", ct);

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        var ex = await Assert.ThrowsAsync<SqliteException>(() => DeleteUserRawAsync(connection, uploader.Id, ct));
        Assert.Equal(SqliteConstraintTrigger, ex.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task MessagesTable_DefinesExpectedCheckConstraints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'Messages';";

        string? sql = (string?)await command.ExecuteScalarAsync(ct);

        Assert.NotNull(sql);
        Assert.Contains("CK_Messages_Message_Target", sql, StringComparison.Ordinal);
        Assert.Contains("CK_Messages_Message_Content", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Messages_ValidBoundaryRows_Succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("chk_s_" + s);
        var recipient = TestData.MakeAccount("chk_r_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, "x", ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, " x ", ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, null, ct);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Messages_AdditionalInvalidCheckConstraintRows_ThrowCheckError(string content)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("chk_bad_s_" + s);
        var recipient = TestData.MakeAccount("chk_bad_r_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        var ex = await Assert.ThrowsAsync<SqliteException>(() =>
            InsertRawMessageAsync(connection, sender.Id, recipient.Id, content, ct));
        Assert.Equal(SqliteConstraintError, ex.SqliteErrorCode);
        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public async Task AttachmentsTable_RequiresPositiveSize(int size, bool valid)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var uploader = TestData.MakeAccount("size_" + TestData.Suffix());
        Assert.True(await scope.Repository.TryCreateAccountAsync(uploader, ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Attachments (Id, UploaderId, FileName, ContentType, SizeBytes, CreatedAt) " +
            "VALUES ($id, $uploader, 'a.txt', 'text/plain', $size, 1);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$uploader", TempDbScope.ToSqliteGuid(uploader.Id));
        command.Parameters.AddWithValue("$size", size);

        if (valid)
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(ct));
            return;
        }

        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(ct));
        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task AddMessageAsync_RejectsUnknownUsersWhenForeignKeysEnabled()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);

        Assert.Null(await scope.Repository.AddMessageAsync(Guid.NewGuid(), Guid.NewGuid(), "blocked", ct));
    }

    [Fact]
    public async Task InitializeAsync_IsIdempotentAndPreservesExistingData()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var seed = TestData.MakeAccount("startup_seed_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(seed, ct));

        await scope.Repository.InitializeAsync(ct);

        var fetched = await scope.Repository.FindAccountByIdAsync(seed.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(seed.Username, fetched.Username);
    }

    [Fact]
    public async Task DateTimeOffsetColumns_AreStoredAsSqliteIntegerTicks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("startup_sender_" + s);
        var recipient = TestData.MakeAccount("startup_recip_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));

        var msg = await scope.Repository.AddMessageAsync(sender.Id, recipient.Id, "tick check", ct);
        Assert.NotNull(msg);
        var edited = await scope.Repository.EditMessageAsync(msg.Id, "tick check edited", sender.Id, ct);
        Assert.NotNull(edited);

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);

        await using (var userCmd = connection.CreateCommand())
        {
            userCmd.CommandText = "SELECT typeof(CreatedAt) FROM Users WHERE Id = $id;";
            userCmd.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(sender.Id));
            Assert.Equal("integer", (string?)await userCmd.ExecuteScalarAsync(ct));
        }

        await using (var msgCmd = connection.CreateCommand())
        {
            msgCmd.CommandText = "SELECT typeof(SentAt), typeof(EditedAt) FROM Messages WHERE Id = $id;";
            msgCmd.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(msg.Id));
            await using var reader = await msgCmd.ExecuteReaderAsync(ct);
            Assert.True(await reader.ReadAsync(ct));
            Assert.Equal("integer", reader.GetString(0));
            Assert.Equal("integer", reader.GetString(1));
        }
    }

    [Fact]
    public async Task DeleteUser_RestrictsReferencedSenderAndRecipient_AllowsUnreferenced()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var senderOnly = TestData.MakeAccount("fk_sender_" + s);
        var recipientOnly = TestData.MakeAccount("fk_recip_" + s);
        var unreferenced = TestData.MakeAccount("fk_free_" + s);

        Assert.True(await scope.Repository.TryCreateAccountAsync(senderOnly, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipientOnly, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(unreferenced, ct));
        Assert.NotNull(await scope.Repository.AddMessageAsync(senderOnly.Id, recipientOnly.Id, "fk guard", ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        var senderEx = await Assert.ThrowsAsync<SqliteException>(() => DeleteUserRawAsync(connection, senderOnly.Id, ct));
        Assert.Equal(SqliteConstraintError, senderEx.SqliteErrorCode);
        Assert.Equal(SqliteConstraintTrigger, senderEx.SqliteExtendedErrorCode);
        Assert.Contains("FOREIGN KEY constraint failed", senderEx.Message, StringComparison.OrdinalIgnoreCase);

        var recipientEx = await Assert.ThrowsAsync<SqliteException>(() => DeleteUserRawAsync(connection, recipientOnly.Id, ct));
        Assert.Equal(SqliteConstraintError, recipientEx.SqliteErrorCode);
        Assert.Equal(SqliteConstraintTrigger, recipientEx.SqliteExtendedErrorCode);
        Assert.Contains("FOREIGN KEY constraint failed", recipientEx.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(1, await DeleteUserRawAsync(connection, unreferenced.Id, ct));
    }

    [Fact]
    public async Task DeleteUser_CascadesToReactionsOfUnreferencedReactor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("cas_s_" + s);
        var recipient = TestData.MakeAccount("cas_r_" + s);
        var reactorOnly = TestData.MakeAccount("cas_o_" + s);

        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(reactorOnly, ct));

        var msg = await scope.Repository.AddMessageAsync(sender.Id, recipient.Id, "m1", ct);
        Assert.NotNull(msg);
        Assert.NotNull(await scope.Repository.ToggleReactionAsync(msg.Id, reactorOnly.Id, "👍", ct));
        Assert.NotNull(await scope.Repository.ToggleReactionAsync(msg.Id, sender.Id, "🔥", ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        Assert.Equal(1, await DeleteUserRawAsync(connection, reactorOnly.Id, ct));

        await using var countCmd = connection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM MessageReactions WHERE MessageId = $id;";
        countCmd.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(msg.Id));
        Assert.Equal(1, Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task UsernameCheckConstraint_ValidValues_Succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        string[] validUsernames = ["abc", new string('a', 32), "A_z-0.9"];
        foreach (string username in validUsernames)
            await InsertRawUserAsync(connection, username, TestData.RandomEmail(), ct);
    }

    [Fact]
    public async Task UsernameCheckConstraint_InvalidValues_ThrowCheckConstraintError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);

        string[] invalidUsernames =
        [
            "ab",
            new string('a', 33),
            "bad name",
            "bad@name",
            "bad!name",
            "юзер",
            "a\nb",
            "a\tb"
        ];
        foreach (string username in invalidUsernames)
        {
            var ex = await Assert.ThrowsAsync<SqliteException>(
                () => InsertRawUserAsync(connection, username, TestData.RandomEmail(), ct));
            Assert.Equal(SqliteConstraintError, ex.SqliteErrorCode);
            Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
        }
    }

    [Fact]
    public async Task EmailCheckConstraint_ValidValues_Succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        string s = TestData.Suffix();

        string valid254 = new string('a', 242) + "@example.com";
        Assert.Equal(254, valid254.Length);

        string[] validEmails = ["", "a@b.c", valid254];
        for (int i = 0; i < validEmails.Length; i++)
            await InsertRawUserAsync(connection, $"em_ok_{i}_{s}", validEmails[i], ct);
    }

    [Fact]
    public async Task EmailCheckConstraint_InvalidValues_ThrowCheckConstraintError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        string s = TestData.Suffix();

        string invalid255 = new string('a', 243) + "@example.com";
        Assert.Equal(255, invalid255.Length);

        string[] invalidEmails =
        [
            invalid255,
            "no-at-sign.com",
            "alice@nodot",
            "@example.com",
            "alice@.com",
            "alice@example.",
            "a@@b.com",
            "a@b@c.com",
            "a b@example.com",
            "ал@example.com"
        ];
        for (int i = 0; i < invalidEmails.Length; i++)
        {
            var ex = await Assert.ThrowsAsync<SqliteException>(
                () => InsertRawUserAsync(connection, $"em_bad_{i}_{s}", invalidEmails[i], ct));
            Assert.Equal(SqliteConstraintError, ex.SqliteErrorCode);
            Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
        }
    }

    private static async Task<Dictionary<string, bool>> GetTableInfoAsync(
        TempDbScope scope,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name, \"notnull\" FROM pragma_table_info('{tableName}');";
        var info = new Dictionary<string, bool>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            info[reader.GetString(0)] = reader.GetInt32(1) != 0;
        return info;
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(
        TempDbScope scope,
        string tableName,
        CancellationToken cancellationToken)
    {
        var info = await GetTableInfoAsync(scope, tableName, cancellationToken);
        return new HashSet<string>(info.Keys, StringComparer.Ordinal);
    }

    private static async Task InsertRawUserAsync(
        SqliteConnection connection,
        string username,
        string email,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Users (Id, Username, PasswordHash, PasswordSalt, Email, CreatedAt) " +
            "VALUES ($id, $username, $hash, $salt, $email, $createdAt);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$username", username);
        command.Parameters.AddWithValue("$hash", "raw-hash");
        command.Parameters.AddWithValue("$salt", "raw-salt");
        command.Parameters.AddWithValue("$email", email);
        command.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertRawMessageAsync(
        SqliteConnection connection,
        Guid senderId,
        Guid recipientId,
        string? content,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Messages (Id, SenderId, RecipientId, Content, SentAt, IsEdited, EditedAt) " +
            "VALUES ($id, $senderId, $recipientId, $content, $sentAt, 0, NULL);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$senderId", TempDbScope.ToSqliteGuid(senderId));
        command.Parameters.AddWithValue("$recipientId", TempDbScope.ToSqliteGuid(recipientId));
        command.Parameters.AddWithValue("$content", (object?)content ?? DBNull.Value);
        command.Parameters.AddWithValue("$sentAt", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertRawRoomAsync(
        SqliteConnection connection,
        Guid ownerId,
        string name,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Rooms (Id, Name, OwnerId, IsPublic, CreatedAt) " +
            "VALUES ($id, $name, $ownerId, 1, $createdAt);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$ownerId", TempDbScope.ToSqliteGuid(ownerId));
        command.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> DeleteRoomRawAsync(
        SqliteConnection connection,
        Guid roomId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Rooms WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(roomId));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> DeleteUserRawAsync(
        SqliteConnection connection,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Users WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(userId));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}