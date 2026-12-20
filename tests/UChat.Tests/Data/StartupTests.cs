using Microsoft.Data.Sqlite;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class StartupTests
{
    private const int SqliteConstraintError = 19;
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintUnique = 2067;
    private const int SqliteConstraintTrigger = 1811;
    private const string InitialMigrationId = "20261219095849_InitialCreate";
    private const string Wave1MigrationId = "20261220064850_Uchat2.0_Wave1";
    private const string Wave1FixMigrationId = "20261220112439_Uchat2.0_Wave1_ReactionKeyAndAttachmentIndex";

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

        string[] expected = [InitialMigrationId, Wave1MigrationId, Wave1FixMigrationId];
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

        string[] expected = ["DisplayName", "Bio", "AvatarColor", "AvatarData"];
        foreach (string col in expected)
            Assert.Contains(col, columns);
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
    public async Task MessagesTable_HasAttachmentColumnsAndNullableContent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        var info = await GetTableInfoAsync(scope, "Messages", ct);

        string[] expected =
        [
            "AttachmentUrl", "AttachmentName", "AttachmentContentType", "AttachmentSizeBytes"
        ];
        foreach (string col in expected)
            Assert.True(info.ContainsKey(col), $"Missing column: {col}");

        Assert.False(info["Content"]);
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
    public async Task Schema_HasWave1IndexesAndNoLegacyReactionIndexes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name, sql FROM sqlite_master " +
            "WHERE type = 'index' AND tbl_name IN ('Messages', 'MessageReactions') AND sql IS NOT NULL;";

        var indexes = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            indexes[reader.GetString(0)] = reader.GetString(1);

        Assert.True(indexes.ContainsKey("IX_Messages_AttachmentUrl"));
        Assert.Contains("UNIQUE", indexes["IX_Messages_AttachmentUrl"], StringComparison.OrdinalIgnoreCase);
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
    public async Task MessagesTable_DefinesExpectedCheckConstraints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        await using var connection = await scope.OpenConnectionAsync(foreignKeys: false, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'Messages';";

        string? sql = (string?)await command.ExecuteScalarAsync(ct);

        Assert.NotNull(sql);
        Assert.Contains("CK_Messages_Message_Attachment", sql, StringComparison.Ordinal);
        Assert.Contains("CK_Messages_Message_Content", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Messages_ValidBoundaryRowsAndMultipleNullAttachmentUrls_Succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("chk_s_" + s);
        var recipient = TestData.MakeAccount("chk_r_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, "text 1", null, null, null, null, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, "text 2", null, null, null, null, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, null, "att/1", "a.bin", "application/octet-stream", 1, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, "   ", "att/2", "b.png", "image/png", 128, ct);
    }

    [Theory]
    [InlineData("", null, null, null, null)]
    [InlineData("   ", null, null, null, null)]
    [InlineData("caption", null, "file.txt", null, null)]
    [InlineData("caption", "att/neg", "file.txt", "text/plain", -1L)]
    public async Task Messages_AdditionalInvalidCheckConstraintRows_ThrowCheckError(
        string? content, string? url, string? name, string? contentType, long? size)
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
            InsertRawMessageAsync(connection, sender.Id, recipient.Id, content, url, name, contentType, size, ct));
        Assert.Equal(SqliteConstraintError, ex.SqliteErrorCode);
        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task MessagesAttachmentUrlIndex_RejectsDuplicateNonNullUrls()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_startup_", ct);
        string s = TestData.Suffix();
        var sender = TestData.MakeAccount("uniq_s_" + s);
        var recipient = TestData.MakeAccount("uniq_r_" + s);
        Assert.True(await scope.Repository.TryCreateAccountAsync(sender, ct));
        Assert.True(await scope.Repository.TryCreateAccountAsync(recipient, ct));

        await using var connection = await scope.OpenConnectionAsync(foreignKeys: true, ct);
        await InsertRawMessageAsync(connection, sender.Id, recipient.Id, "one", "att/dup", "a.txt", "text/plain", 10, ct);

        var ex = await Assert.ThrowsAsync<SqliteException>(() =>
            InsertRawMessageAsync(connection, sender.Id, recipient.Id, "two", "att/dup", "b.txt", "text/plain", 20, ct));
        Assert.Equal(SqliteConstraintError, ex.SqliteErrorCode);
        Assert.Equal(SqliteConstraintUnique, ex.SqliteExtendedErrorCode);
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
        string? attachmentUrl,
        string? attachmentName,
        string? attachmentContentType,
        long? attachmentSizeBytes,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Messages (Id, SenderId, RecipientId, Content, SentAt, IsEdited, EditedAt, " +
            "AttachmentUrl, AttachmentName, AttachmentContentType, AttachmentSizeBytes) " +
            "VALUES ($id, $senderId, $recipientId, $content, $sentAt, 0, NULL, $url, $name, $type, $size);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$senderId", TempDbScope.ToSqliteGuid(senderId));
        command.Parameters.AddWithValue("$recipientId", TempDbScope.ToSqliteGuid(recipientId));
        command.Parameters.AddWithValue("$content", (object?)content ?? DBNull.Value);
        command.Parameters.AddWithValue("$sentAt", DateTimeOffset.UtcNow.UtcTicks);
        command.Parameters.AddWithValue("$url", (object?)attachmentUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", (object?)attachmentName ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (object?)attachmentContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$size", (object?)attachmentSizeBytes ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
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