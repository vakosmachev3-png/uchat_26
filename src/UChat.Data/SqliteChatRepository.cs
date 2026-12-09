using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace UChat.Data
{
    public class SqliteChatRepository
    {
        private const int SqliteConstraintError = 19; // SQLITE_CONSTRAINT

        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext(); // OnConfiguring creates the directory
            await db.Database.MigrateAsync(cancellationToken);
        }
    }
}
