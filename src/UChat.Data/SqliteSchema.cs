using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.IO;

namespace UChat.Data;

internal class AppDbContext : DbContext
{
    private const string DatabasePathVariable = "UCHAT_DATA";
    private static readonly string? RepositoryRoot = FindRepositoryRoot();

    public virtual DbSet<UserData> Users { get; set; }
    public virtual DbSet<MessageData> Messages { get; set; }
    public virtual DbSet<MessageReactionData> MessageReactions { get; set; }

    public static string DatabaseDirectory
    {
        get
        {
            string? fromEnv = Environment.GetEnvironmentVariable(DatabasePathVariable);
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return fromEnv;

            return Path.Combine(RepositoryRoot ?? Directory.GetCurrentDirectory(), "data");
        }
    }
    public static string DatabasePath => Path.Combine(DatabaseDirectory, "uchat.db");


    private static string? FindRepositoryRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (dir.EnumerateFiles("*.sln").Any() || dir.EnumerateFiles("*.slnx").Any())
                    return dir.FullName;
            }
        }
        return null;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        string directory = DatabaseDirectory;
        // Create the target directory if it is missing.
        Directory.CreateDirectory(directory);   // does nothing if it already exists

        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "uchat.db")
        }.ToString();

        optionsBuilder
            .UseSqlite(connectionString)
            .AddInterceptors(SqlitePragmaInterceptor.Instance);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // The SQLite provider can't ORDER BY / compare DateTimeOffset columns,
        // so every DateTimeOffset is stored as UTC ticks (INTEGER).
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<DateTimeOffsetToUtcTicksConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserData>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.Username).IsUnique();
            e.HasIndex(u => u.Email).IsUnique().HasFilter("\"Email\" <> ''");

            e.Property(u => u.Username)
                .IsRequired()
                .HasMaxLength(32)
                .UseCollation("NOCASE");
            e.Property(u => u.PasswordHash).IsRequired();
            e.Property(u => u.PasswordSalt).IsRequired();
            e.Property(u => u.Email)
                .IsRequired()
                .HasMaxLength(254)
                .UseCollation("NOCASE");
            e.Property(u => u.DisplayName)
                .HasMaxLength(64);
            e.Property(u => u.Bio)
                .HasMaxLength(256);
            e.Property(u => u.CreatedAt).IsRequired();
            e.Property(u => u.AvatarColor);
            e.Property(u => u.AvatarData);

            e.ToTable(t =>
            {
                // SQLite ignores HasMaxLength, so the length is checked here.
                t.HasCheckConstraint("CK_Users_Usernames_Format",
                    "length(Username) >= 3 AND length(Username) <= 32 " +
                    "AND Username NOT GLOB '*[^A-Za-z0-9_.-]*'");

                // Empty means "no email". Otherwise: x@y.z, exactly one '@', printable ASCII without spaces.
                t.HasCheckConstraint("CK_Users_Email_Format",
                    "Email = '' OR (length(Email) <= 254 " +
                    "AND Email LIKE '_%@_%._%' AND Email NOT LIKE '%@%@%' " +
                    "AND Email NOT GLOB '*[^!-~]*')");
            });
        });

        modelBuilder.Entity<MessageData>(e =>
        {
            e.HasKey(m => m.Id);
            e.Property(m => m.Content);
            e.Property(m => m.SentAt).IsRequired();

            e.HasOne(m => m.Sender)
                .WithMany()
                .HasForeignKey(m => m.SenderId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(m => m.Recipient)
                .WithMany()
                .HasForeignKey(m => m.RecipientId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(m => m.SenderId);
            e.HasIndex(m => m.RecipientId);
            e.HasIndex(m => m.SentAt);
            e.HasIndex(m => m.AttachmentUrl).IsUnique();

            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Messages_Message_Content",
                    "(Content IS NOT NULL AND length(trim(Content)) > 0) OR AttachmentUrl IS NOT NULL");
                t.HasCheckConstraint("CK_Messages_Message_Attachment",
                    "(AttachmentUrl IS NULL AND AttachmentName IS NULL AND AttachmentContentType IS NULL AND AttachmentSizeBytes IS NULL) " +
                    "OR " +
                    "(AttachmentUrl IS NOT NULL AND AttachmentName IS NOT NULL AND AttachmentContentType IS NOT NULL AND AttachmentSizeBytes > 0)");

            });
        });
        modelBuilder.Entity<MessageReactionData>(e =>
        {
            e.HasKey(r => new { r.MessageId, r.UserId, r.Emoji });

            e.Property(r => r.Emoji)
                .IsRequired()
                .HasMaxLength(16);

            e.HasOne(r => r.Message)
                .WithMany()
                .HasForeignKey(r => r.MessageId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(r => r.UserId);
        });
    }
}

internal class UserData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    [EmailAddress]
    public string? Email { get; set; } = string.Empty;
    public string? DisplayName { get; set; } = null;
    public string? Bio { get; set; } = null;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? AvatarColor { get; set; } = null;
    public byte[]? AvatarData { get; set; } = null;

    public UserData() { }
}

internal class MessageData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SenderId { get; set; }
    public UserData? Sender { get; set; }
    public Guid RecipientId { get; set; }
    public UserData? Recipient { get; set; }
    public string? Content { get; set; }
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
    public bool IsEdited { get; set; } = false;
    public DateTimeOffset? EditedAt { get; set; } = null;
    public string? AttachmentUrl { get; set; } = null;
    public string? AttachmentName { get; set; } = null;
    public string? AttachmentContentType { get; set; } = null;
    public long? AttachmentSizeBytes { get; set; } = null;

    public MessageData() { }
}

internal class MessageReactionData
{
    public Guid MessageId { get; set; }
    public MessageData? Message { get; set; }
    public Guid UserId { get; set; }
    public UserData? User { get; set; }
    public string Emoji { get; set; } = string.Empty;

    public MessageReactionData() { }

}

internal sealed class DateTimeOffsetToUtcTicksConverter : ValueConverter<DateTimeOffset, long>
{
    public DateTimeOffsetToUtcTicksConverter()
        : base(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero)) { }
}

internal sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    public static readonly SqlitePragmaInterceptor Instance = new();

    private const string Pragmas = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = connection.CreateCommand();
        command.CommandText = Pragmas;
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = Pragmas;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}