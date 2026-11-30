using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FixCampus.Web.Services;

public static class ListingPhotoFiles
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRequestBytes = MaxBytes + 64 * 1024;
    public const string KeyPrefix = "ilanlar/";

    public static string Key(Guid listingId, Guid photoId, string extension)
        => $"{KeyPrefix}{listingId:N}/{photoId:N}{extension}";

    public static string Url(Guid listingId) => $"/api/ilanlar/{listingId}/fotograf";

    public static string? WebUrl(Guid listingId, string type, string? path)
    {
        if (path?.StartsWith(KeyPrefix, StringComparison.Ordinal) != true)
            return path;

        return type is "Kayip" or "Buluntu" ? $"/Ilanlar/{listingId}/Fotograf" : null;
    }

    public static Task DeleteIfManagedAsync(SupabasePhotoStorage? storage, IlanFotografi? photo, CancellationToken ct)
    {
        if (photo is null || ContentType(photo.IlanId, photo.Id, photo.DosyaYolu) is null)
            return Task.CompletedTask;

        return (storage ?? throw new InvalidOperationException("Supabase Storage yapılandırması eksik."))
            .DeleteAsync(photo.DosyaYolu, ct);
    }

    public static string? ContentType(Guid listingId, Guid photoId, string path)
    {
        var extension = Path.GetExtension(path);
        return path == Key(listingId, photoId, extension) ? ContentType(extension) : null;
    }

    public static string? ContentType(string extension) => extension switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => null
    };

    public static async Task<string?> ReadExtensionAsync(Stream file, string fileName, string? declaredType, CancellationToken ct)
    {
        var prefix = new byte[12];
        var length = await file.ReadAtLeastAsync(prefix, prefix.Length, false, ct);
        file.Position = 0;
        if (length < prefix.Length)
            return null;

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var actual = prefix switch
        {
            [0xff, 0xd8, 0xff, ..] => ".jpg",
            [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, ..] => ".png",
            _ when prefix.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                   prefix.AsSpan(8, 4).SequenceEqual("WEBP"u8) => ".webp",
            _ => null
        };
        if (actual is null || (extension == ".jpeg" ? ".jpg" : extension) != actual)
            return null;

        return string.IsNullOrEmpty(declaredType) ||
            string.Equals(declaredType, "application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(declaredType, ContentType(actual), StringComparison.OrdinalIgnoreCase) ? actual : null;
    }

    public static async Task<IDbContextTransaction> BeginWriteAsync(FixCampusDbContext db, Guid id, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Serialize photo changes with listing edits and deletion along the normal PostgreSQL paths.
            await db.Database.SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM "Ilanlar" WHERE "Id" = {id} FOR UPDATE
                """).ToListAsync(ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
