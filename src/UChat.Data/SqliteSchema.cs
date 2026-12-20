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
    public virtual DbSet<AttachmentData> Attachments { get; set; }
    public virtual DbSet<ContactData> Contacts { get; set; }
    public virtual DbSet<PinnedUserData> PinnedUsers { get; set; }
    public virtual DbSet<RoomData> Rooms { get; set; }
    public virtual DbSet<RoomMemberData> RoomMembers { get; set; }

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
            e.Property(u => u.AvatarUrl);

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
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(m => m.Room)
                .WithMany()
                .HasForeignKey(m => m.RoomId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(m => m.SenderId);
            e.HasIndex(m => m.RecipientId);
            e.HasIndex(m => m.SentAt);
            e.HasIndex(m => m.RoomId);

            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Messages_Message_Content",
                    "Content IS NULL OR length(trim(Content)) > 0");
                t.HasCheckConstraint("CK_Messages_Message_Target",
                    "(RecipientId IS NULL) != (RoomId IS NULL)");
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

        modelBuilder.Entity<AttachmentData>(e =>
        {
            e.HasKey(a => a.Id);
            e.Property(a => a.FileName).IsRequired();
            e.Property(a => a.ContentType).IsRequired();

            e.HasOne(a => a.Uploader)
                .WithMany()
                .HasForeignKey(a => a.UploaderId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(a => a.Message)
                .WithMany(m => m.Attachments)
                .HasForeignKey(a => a.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint("CK_Attachments_Size", "SizeBytes > 0"));
        });

        modelBuilder.Entity<ContactData>(e =>
        {
            e.HasKey(c => new { c.OwnerId, c.ContactUserId });

            e.HasOne(c => c.Owner)
                .WithMany()
                .HasForeignKey(c => c.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(c => c.ContactUser)
                .WithMany()
                .HasForeignKey(c => c.ContactUserId)
                .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint("CK_Contacts_NotSelf", "OwnerId <> ContactUserId"));
        });

        modelBuilder.Entity<PinnedUserData>(e =>
        {
            e.HasKey(p => new { p.OwnerId, p.PinnedUserId });

            e.HasOne(p => p.Owner)
                .WithMany()
                .HasForeignKey(p => p.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(p => p.PinnedUser)
                .WithMany()
                .HasForeignKey(p => p.PinnedUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoomData>(e =>
        {
            e.HasKey(r => r.Id);
            e.Property(r => r.Name)
                .IsRequired()
                .HasMaxLength(64);
            e.Property(r => r.Description)
                .HasMaxLength(256);

            e.HasOne(r => r.Owner)
                .WithMany()
                .HasForeignKey(r => r.OwnerId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            e.ToTable(t => t.HasCheckConstraint("CK_Rooms_Name",
                "length(trim(Name)) > 0 AND length(Name) <= 64"));
        });

        modelBuilder.Entity<RoomMemberData>(e =>
        {
            e.HasKey(m => new { m.RoomId, m.UserId });

            e.HasOne(m => m.Room)
                .WithMany(r => r.Members)
                .HasForeignKey(m => m.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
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
    public string? AvatarUrl { get; set; } = null;

    public UserData() { }
}

internal class MessageData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SenderId { get; set; }
    public UserData? Sender { get; set; }
    public Guid? RecipientId { get; set; }
    public UserData? Recipient { get; set; }
    public Guid? RoomId { get; set; }
    public RoomData? Room { get; set; }
    public string? Content { get; set; }
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
    public bool IsEdited { get; set; } = false;
    public DateTimeOffset? EditedAt { get; set; } = null;
    public List<AttachmentData> Attachments { get; set; } = [];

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

internal class AttachmentData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UploaderId { get; set; }
    public UserData? Uploader { get; set; }
    public Guid? MessageId { get; set; }
    public MessageData? Message { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

internal class ContactData
{
    public Guid OwnerId { get; set; }
    public UserData? Owner { get; set; }
    public Guid ContactUserId { get; set; }
    public UserData? ContactUser { get; set; }
}

internal class PinnedUserData
{
    public Guid OwnerId { get; set; }
    public UserData? Owner { get; set; }
    public Guid PinnedUserId { get; set; }
    public UserData? PinnedUser { get; set; }
    public int Position { get; set; }
}

internal class RoomData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; } = null;
    public Guid OwnerId { get; set; }
    public UserData? Owner { get; set; }
    public bool IsPublic { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<RoomMemberData> Members { get; set; } = [];
}

internal class RoomMemberData
{
    public Guid RoomId { get; set; }
    public RoomData? Room { get; set; }
    public Guid UserId { get; set; }
    public UserData? User { get; set; }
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