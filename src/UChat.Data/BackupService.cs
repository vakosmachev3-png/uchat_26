using System.Globalization;
using System.IO.Compression;
using Microsoft.EntityFrameworkCore;

namespace UChat.Data;

public interface IBackupService
{
    Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default);
}

public sealed class BackupService : IBackupService
{
    public async Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        string directory = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(directory);

        string timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        string path = Path.Combine(directory, $"uchat_{timestamp}.zip");
        string partialPath = path + ".tmp";
        string snapshotPath = path + ".db.tmp";

        try
        {
            await using (var db = new AppDbContext())
                await db.Database.ExecuteSqlAsync($"VACUUM INTO {snapshotPath}", cancellationToken);

            await using (var file = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                await AddFileAsync(archive, snapshotPath, Path.GetFileName(AppDbContext.DatabasePath), cancellationToken);

                foreach (string stored in ListFiles())
                {
                    try
                    {
                        await AddFileAsync(archive, stored, Path.GetRelativePath(AppDbContext.DatabaseDirectory, stored).Replace('\\', '/'), cancellationToken);
                    }
                    catch (FileNotFoundException)
                    {
                        continue;
                    }
                }
            }

            File.Move(partialPath, path);
            return path;
        }
        finally
        {
            File.Delete(snapshotPath);
            File.Delete(partialPath);
        }
    }

    private static string[] ListFiles() =>
        new[] { AttachmentStorage.StorageDirectory, AvatarStorage.StorageDirectory }
            .Where(Directory.Exists)
            .SelectMany(Directory.GetFiles)
            .Where(f => !f.EndsWith(AttachmentStorage.PartialExtension, StringComparison.Ordinal))
            .ToArray();

    private static async Task AddFileAsync(ZipArchive archive, string path, string entryName, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var target = archive.CreateEntry(entryName, CompressionLevel.Fastest).Open();
        await source.CopyToAsync(target, cancellationToken);
    }
}
