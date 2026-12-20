using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UChat.App.ViewModels;

public sealed record LocalAccountData(
    string Username,
    string? DisplayName,
    string? Email,
    string? Bio,
    string AvatarColor,
    byte[]? AvatarData,
    string[] PinnedUsers
);

internal sealed class LocalAccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UChat", "accounts");

    public LocalAccountData? Load(string username)
    {
        var path = GetPath(username);
        if (path is null || !File.Exists(path)) return null;

        try
        {
            return JsonSerializer.Deserialize<LocalAccountData>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Save(LocalAccountData data)
    {
        var path = GetPath(data.Username);
        if (path is null) return;
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOptions));
    }

    private string? GetPath(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant())));
        return Path.Combine(_directory, $"{key}.json");
    }
}
