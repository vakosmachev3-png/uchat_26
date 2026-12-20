using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace UChat.Data
{
    public partial class SqliteChatRepository
    {
        private static readonly Expression<Func<UserData, StoredUser>> ToStoredUser =
            u => new StoredUser(u.Id, u.Username, u.DisplayName, u.AvatarColor, u.AvatarUrl);

        private static async Task<bool> TrySaveAsync(AppDbContext db, CancellationToken cancellationToken)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintError })
            {
                return false;
            }
        }

        public async Task<IReadOnlyList<StoredUser>> SearchUsersAsync(string query, Guid excludeId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<StoredUser>();

            string pattern = BuildContainsPattern(query);
            string email = NormalizeEmail(query);
            await using var db = new AppDbContext();

            return await db.Users
                .Where(u => u.Id != excludeId
                    && (EF.Functions.Like(u.Username, pattern, LikeEscape)
                        || EF.Functions.Like(u.DisplayName!, pattern, LikeEscape)
                        || u.Email == email))
                .OrderBy(u => u.Username)
                .Select(ToStoredUser)
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<StoredUser>> GetPinnedUsersAsync(Guid ownerId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.PinnedUsers
                .Where(p => p.OwnerId == ownerId)
                .OrderBy(p => p.Position)
                .Select(p => p.PinnedUser!)
                .Select(ToStoredUser)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> SetPinnedUsersAsync(Guid ownerId, IReadOnlyList<Guid> pinnedUserIds, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(pinnedUserIds);
            await using var db = new AppDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            await db.PinnedUsers.Where(p => p.OwnerId == ownerId).ExecuteDeleteAsync(cancellationToken);
            db.PinnedUsers.AddRange(pinnedUserIds.Distinct().Select((id, position) => new PinnedUserData
            {
                OwnerId = ownerId,
                PinnedUserId = id,
                Position = position
            }));

            if (!await TrySaveAsync(db, cancellationToken))
                return false;

            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<IReadOnlyList<StoredUser>> GetContactsAsync(Guid ownerId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.Contacts
                .Where(c => c.OwnerId == ownerId)
                .Select(c => c.ContactUser!)
                .OrderBy(u => u.Username)
                .Select(ToStoredUser)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> AddContactAsync(Guid ownerId, Guid contactUserId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            db.Contacts.Add(new ContactData { OwnerId = ownerId, ContactUserId = contactUserId });
            return await TrySaveAsync(db, cancellationToken);
        }

        public async Task<bool> RemoveContactAsync(Guid ownerId, Guid contactUserId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.Contacts
                .Where(c => c.OwnerId == ownerId && c.ContactUserId == contactUserId)
                .ExecuteDeleteAsync(cancellationToken) > 0;
        }
    }
}
