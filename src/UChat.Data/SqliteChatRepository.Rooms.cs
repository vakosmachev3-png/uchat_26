using Microsoft.EntityFrameworkCore;

namespace UChat.Data
{
    public partial class SqliteChatRepository
    {
        public const int MaxRoomNameLength = 64;
        public const int MaxRoomDescriptionLength = 256;

        public async Task<StoredRoom?> CreateRoomAsync(Guid ownerId, string name, string? description, bool isPublic, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            name = name.Trim();
            if (name.Length > MaxRoomNameLength)
                throw new ArgumentException($"Room name cannot exceed {MaxRoomNameLength} characters.", nameof(name));
            description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            if (description?.Length > MaxRoomDescriptionLength)
                throw new ArgumentException($"Room description cannot exceed {MaxRoomDescriptionLength} characters.", nameof(description));

            await using var db = new AppDbContext();
            var room = new RoomData { Name = name, Description = description, OwnerId = ownerId, IsPublic = isPublic };
            room.Members.Add(new RoomMemberData { UserId = ownerId });
            db.Rooms.Add(room);

            return await TrySaveAsync(db, cancellationToken)
                ? await GetRoomAsync(room.Id, cancellationToken)
                : null;
        }

        public async Task<StoredRoom?> GetRoomAsync(Guid roomId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await ToStoredRooms(db.Rooms.Where(r => r.Id == roomId))
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<StoredRoom>> GetRoomsAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await ToStoredRooms(db.Rooms
                    .Where(r => r.IsPublic || r.Members.Any(m => m.UserId == userId))
                    .OrderBy(r => r.Name)
                    .ThenBy(r => r.Id))
                .ToListAsync(cancellationToken);
        }

        private static IQueryable<StoredRoom> ToStoredRooms(IQueryable<RoomData> rooms) =>
            rooms.Select(r => new StoredRoom(
                r.Id,
                r.Name,
                r.Description,
                r.OwnerId,
                r.IsPublic,
                r.CreatedAt,
                r.Members
                    .Select(m => m.User!)
                    .OrderBy(u => u.Username)
                    .Select(u => new StoredUser(u.Id, u.Username, u.DisplayName, u.AvatarColor, u.AvatarUrl))
                    .ToList()));

        public async Task<bool> IsRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.RoomMembers.AnyAsync(m => m.RoomId == roomId && m.UserId == userId, cancellationToken);
        }

        public async Task<bool> JoinRoomAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.Rooms.AnyAsync(r => r.Id == roomId && r.IsPublic, cancellationToken)
                && await AddRoomMemberAsync(roomId, userId, cancellationToken);
        }

        public async Task<bool> AddRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            db.RoomMembers.Add(new RoomMemberData { RoomId = roomId, UserId = userId });
            return await TrySaveAsync(db, cancellationToken);
        }

        public async Task<bool> RemoveRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext();
            return await db.RoomMembers
                .Where(m => m.RoomId == roomId && m.UserId == userId && m.Room!.OwnerId != userId)
                .ExecuteDeleteAsync(cancellationToken) > 0;
        }
    }
}
