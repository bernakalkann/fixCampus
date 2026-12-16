using System.Data.Common;
using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Services;

public sealed record ListingOperationResult(
    bool Success,
    string? ErrorMessage = null,
    bool IsForbidden = false,
    bool IsNotFound = false,
    Guid? ListingId = null,
    bool IsUnavailable = false
);

public interface IListingService
{
    Task<PagedListingsResponse> GetListingsAsync(string? tur, Guid? kategoriId, string? arama, int sayfa, int sayfaBoyutu, CancellationToken ct = default);
    Task<PagedListingsResponse> GetListingsAsync(string? tur, Guid? kategoriId, string? arama, int sayfa, int sayfaBoyutu, Guid? currentUserId, CancellationToken ct = default)
        => GetListingsAsync(tur, kategoriId, arama, sayfa, sayfaBoyutu, ct);
    Task<PagedListingsResponse> GetListingsAsync(string? tur, Guid? kategoriId, string? arama, int sayfa, int sayfaBoyutu, Guid? currentUserId, bool lostFoundOnly, string? durum, CancellationToken ct = default)
        => GetListingsAsync(tur, kategoriId, arama, sayfa, sayfaBoyutu, currentUserId, ct);
    Task<ListingDetailResponse?> GetListingByIdAsync(Guid id, Guid? currentUserId, bool isAdmin, CancellationToken ct = default);
    Task<IReadOnlyList<ListingSummaryResponse>> GetUserListingsAsync(Guid userId, string? tur = null, CancellationToken ct = default);
    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(string? tur = null, CancellationToken ct = default);
    Task<ListingOperationResult> CreateListingAsync(CreateListingRequest request, Guid userId, string userDisplayName, string userEmail, CancellationToken ct = default);
    Task<ListingOperationResult> UpdateListingAsync(Guid id, UpdateListingRequest request, Guid currentUserId, bool isAdmin, CancellationToken ct = default);
    Task<ListingOperationResult> DeleteListingAsync(Guid id, Guid currentUserId, bool isAdmin, CancellationToken ct = default);
    Task<ListingOperationResult> SetLostFoundStatusAsync(Guid id, Guid ownerId, bool resolved, CancellationToken ct = default);
    Task<ListingOperationResult> UpdateListingStatusAsync(Guid id, string yeniDurum, Guid currentUserId, CancellationToken ct = default)
        => throw new NotSupportedException(nameof(UpdateListingStatusAsync));
    Task<ListingOperationResult> SaveListingPhotoAsync(Guid listingId, IFormFile file, Guid currentUserId, bool replaceExisting = false, CancellationToken ct = default)
        => throw new NotSupportedException(nameof(SaveListingPhotoAsync));
    Task<ListingOperationResult> DeleteListingPhotoAsync(Guid listingId, Guid currentUserId, CancellationToken ct = default)
        => throw new NotSupportedException(nameof(DeleteListingPhotoAsync));
    Task<ParticipationOperationResult> JoinListingAsync(Guid listingId, Guid userId, string userDisplayName = "Kampüs Öğrencisi", string userEmail = "ogrenci@ankara.edu.tr", CancellationToken ct = default);
    Task<ParticipationOperationResult> LeaveListingAsync(Guid listingId, Guid userId, CancellationToken ct = default);
}

public sealed class ListingService(
    FixCampusDbContext db,
    IListingValidator validator,
    ILogger<ListingService> logger,
    TimeProvider? clock = null,
    SupabasePhotoStorage? photoStorage = null) : IListingService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(string? tur = null, CancellationToken ct = default)
    {
        var query = db.Kategoriler.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(tur))
        {
            var normalizedTur = tur.Trim();
            query = query.Where(k => k.Tur == normalizedTur);
        }

        return await query
            .OrderBy(k => k.Tur)
            .ThenBy(k => k.Ad)
            .ThenBy(k => k.Id)
            .Select(k => new CategoryDto(k.Id, k.Ad, k.Tur))
            .ToListAsync(ct);
    }

    public Task<PagedListingsResponse> GetListingsAsync(
        string? tur,
        Guid? kategoriId,
        string? arama,
        int sayfa,
        int sayfaBoyutu,
        CancellationToken ct = default) =>
        GetListingsAsync(tur, kategoriId, arama, sayfa, sayfaBoyutu, currentUserId: null, lostFoundOnly: false, durum: null, ct);

    public Task<PagedListingsResponse> GetListingsAsync(
        string? tur,
        Guid? kategoriId,
        string? arama,
        int sayfa,
        int sayfaBoyutu,
        Guid? currentUserId,
        CancellationToken ct = default) =>
        GetListingsAsync(tur, kategoriId, arama, sayfa, sayfaBoyutu, currentUserId, lostFoundOnly: false, durum: null, ct);

    public async Task<PagedListingsResponse> GetListingsAsync(
        string? tur,
        Guid? kategoriId,
        string? arama,
        int sayfa,
        int sayfaBoyutu,
        Guid? currentUserId,
        bool lostFoundOnly,
        string? durum,
        CancellationToken ct = default)
    {
        (sayfa, sayfaBoyutu) = ListingQueries.Normalize(sayfa, sayfaBoyutu);
        var query = ListingQueries.Filter(
            db.Ilanlar.AsNoTracking(),
            db.Database.IsNpgsql(),
            tur,
            kategoriId,
            arama,
            lostFoundOnly: lostFoundOnly,
            visibleAtUtc: _clock.GetUtcNow());

        if (!string.IsNullOrWhiteSpace(durum))
        {
            var normalizedDurum = durum.Trim();
            if (normalizedDurum is "Aktif" or "Cozuldu")
            {
                query = query.Where(i => i.Durum == normalizedDurum);
            }
        }

        var totalCount = await query.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)sayfaBoyutu));
        var userId = currentUserId ?? Guid.Empty;

        var items = await ListingQueries.Page(query, sayfa, sayfaBoyutu)
            .Select(i => new ListingSummaryResponse(
                i.Id,
                i.SahipId,
                i.Sahip != null ? i.Sahip.AdSoyad : "Kampüs Öğrencisi",
                i.KategoriId,
                i.Kategori != null ? i.Kategori.Ad : "Genel",
                i.Baslik,
                i.Aciklama,
                i.Tur,
                i.Yer,
                i.BulusmaTarihi,
                i.Durum,
                i.OlusturulmaTarihi,
                i.Katilimlar.Count,
                i.Fotograflar.OrderBy(f => f.YuklemeTarihi).Select(f => f.DosyaYolu).FirstOrDefault()
            )
            {
                IsJoined = userId != Guid.Empty && i.Katilimlar.Any(k => k.ProfilId == userId)
            })
            .ToListAsync(ct);

        return new PagedListingsResponse(items.Select(WithPhotoUrl).ToList(), totalCount, sayfa, sayfaBoyutu, totalPages);
    }

    public async Task<ListingDetailResponse?> GetListingByIdAsync(
        Guid id,
        Guid? currentUserId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        var ilan = await db.Ilanlar
            .AsNoTracking()
            .Include(i => i.Sahip)
            .Include(i => i.Kategori)
            .Include(i => i.Katilimlar)
                .ThenInclude(k => k.Profil)
            .Include(i => i.Fotograflar.OrderBy(f => f.YuklemeTarihi))
            .Where(i => i.Id == id && i.Durum != "Gizli")
            .FirstOrDefaultAsync(ct);

        if (ilan is null)
        {
            return null;
        }

        var isOwner = currentUserId.HasValue && ilan.SahipId == currentUserId.Value;
        var now = _clock.GetUtcNow();
        var isExpired = ilan.Tur == "Sosyal" && (!ilan.BulusmaTarihi.HasValue || ilan.BulusmaTarihi.Value <= now);
        var isJoined = currentUserId.HasValue && ilan.Katilimlar.Any(k => k.ProfilId == currentUserId.Value);

        // Berna'nın GET /api/ilanlar/{id}/katilimcilar kuralıyla uyumlu olarak
        // katılımcı ad-soyad, bölüm ve sınıf bilgisi yalnızca ilan sahibine gösterilir.
        IReadOnlyList<ParticipantResponse> participants = isOwner
            ? ilan.Katilimlar
                .OrderBy(k => k.KatilimTarihi)
                .ThenBy(k => k.Id)
                .Select(k => new ParticipantResponse(
                    k.Profil?.AdSoyad ?? "Kampüs Öğrencisi",
                    k.Profil?.Bolum,
                    k.Profil?.Sinif))
                .ToList()
            : [];

        return new ListingDetailResponse(
            ilan.Id,
            ilan.SahipId,
            ilan.Sahip?.AdSoyad ?? "Kampüs Öğrencisi",
            ilan.KategoriId,
            ilan.Kategori?.Ad ?? "Genel",
            ilan.Baslik,
            ilan.Aciklama,
            ilan.Tur,
            ilan.Yer,
            ilan.BulusmaTarihi,
            ilan.Durum,
            ilan.OlusturulmaTarihi,
            ilan.Katilimlar.Count,
            ilan.Fotograflar.OrderBy(f => f.YuklemeTarihi)
                .Select(f => ListingPhotoFiles.WebUrl(ilan.Id, ilan.Tur, f.DosyaYolu)).OfType<string>().ToList(),
            IsOwner: isOwner,
            CanManage: isOwner
        )
        {
            IsJoined = isJoined,
            IsExpired = isExpired,
            Katilimcilar = participants
        };
    }

    public async Task<IReadOnlyList<ListingSummaryResponse>> GetUserListingsAsync(Guid userId, string? tur = null, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var query = db.Ilanlar
            .AsNoTracking()
            .Include(i => i.Sahip)
            .Include(i => i.Kategori)
            .Include(i => i.Katilimlar)
            .Include(i => i.Fotograflar)
            .Where(i => i.SahipId == userId && i.Durum != "Gizli");

        if (!string.IsNullOrWhiteSpace(tur))
        {
            var normalizedTur = tur.Trim();
            query = query.Where(i => i.Tur == normalizedTur);
        }

        var items = await query
            .OrderByDescending(i => i.OlusturulmaTarihi)
            .ThenByDescending(i => i.Id)
            .Select(i => new ListingSummaryResponse(
                i.Id,
                i.SahipId,
                i.Sahip != null ? i.Sahip.AdSoyad : "Kampüs Öğrencisi",
                i.KategoriId,
                i.Kategori != null ? i.Kategori.Ad : "Genel",
                i.Baslik,
                i.Aciklama,
                i.Tur,
                i.Yer,
                i.BulusmaTarihi,
                i.Durum,
                i.OlusturulmaTarihi,
                i.Katilimlar.Count,
                i.Fotograflar.OrderBy(f => f.YuklemeTarihi).Select(f => f.DosyaYolu).FirstOrDefault()
            )
            {
                IsExpired = i.Tur == "Sosyal" && (i.BulusmaTarihi == null || i.BulusmaTarihi <= now),
                IsJoined = i.Katilimlar.Any(k => k.ProfilId == userId)
            })
            .ToListAsync(ct);
        return items.Select(WithPhotoUrl).ToList();
    }

    private static ListingSummaryResponse WithPhotoUrl(ListingSummaryResponse item) =>
        item with { IlkFotografUrl = ListingPhotoFiles.WebUrl(item.Id, item.Tur, item.IlkFotografUrl) };

    public async Task<ListingOperationResult> CreateListingAsync(
        CreateListingRequest request,
        Guid userId,
        string userDisplayName,
        string userEmail,
        CancellationToken ct = default)
    {
        try
        {
            var validation = await validator.ValidateCreateAsync(request, ct);
            if (!validation.IsValid)
                return new ListingOperationResult(false, validation.ErrorMessage, IsUnavailable: validation.IsUnavailable);

            var normalizedTur = request.Tur.Trim();
            var newListing = new Ilan
            {
                Id = Guid.NewGuid(),
                SahipId = userId,
                KategoriId = request.KategoriId,
                Baslik = request.Baslik.Trim(),
                Aciklama = request.Aciklama.Trim(),
                Tur = normalizedTur,
                Yer = request.Yer.Trim(),
                BulusmaTarihi = normalizedTur == "Sosyal" && request.BulusmaTarihi.HasValue
                    ? request.BulusmaTarihi.Value.ToUniversalTime()
                    : null,
                Durum = "Aktif",
                OlusturulmaTarihi = _clock.GetUtcNow()
            };

            await EnsureProfileExistsAsync(userId, userDisplayName, userEmail, ct);

            db.Ilanlar.Add(newListing);
            await db.SaveChangesAsync(ct);
            return new ListingOperationResult(true, ListingId: newListing.Id);
        }
        catch (Exception ex) when (IsWriteFailure(ex, ct))
        {
            logger.LogError(ex, "İlan veritabanına kaydedilemedi.");
            return new ListingOperationResult(false, "İlanın kaydedildiği doğrulanamadı. Tekrar göndermeden önce İlanlarım sayfasını kontrol edin.", IsUnavailable: true);
        }
    }

    private static bool IsWriteFailure(Exception ex, CancellationToken ct) =>
        ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException ||
        ex is OperationCanceledException && !ct.IsCancellationRequested;

    public async Task<ListingOperationResult> UpdateListingAsync(
        Guid id,
        UpdateListingRequest request,
        Guid currentUserId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        try
        {
            var ilan = await db.Ilanlar
                .Where(i => i.Id == id && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ListingOperationResult(false, "İlan bulunamadı.", IsNotFound: true);
            }

            if (ilan.SahipId != currentUserId)
            {
                return new ListingOperationResult(
                    false,
                    "Bu ilanı düzenleme yetkiniz bulunmamaktadır (403 Forbidden). Yalnızca ilan sahibi düzenleyebilir.",
                    IsForbidden: true);
            }

            var effectiveTur = string.IsNullOrWhiteSpace(request.Tur) ? ilan.Tur : request.Tur.Trim();
            if (ilan.Durum == "Cozuldu" && effectiveTur == "Sosyal")
                return new ListingOperationResult(false, LostFoundStatus.InvalidTypeMessage);

            var validation = await validator.ValidateUpdateAsync(request with { Tur = effectiveTur }, ilan.Tur, ct);
            if (!validation.IsValid)
            {
                return new ListingOperationResult(false, validation.ErrorMessage, IsUnavailable: validation.IsUnavailable);
            }

            ilan.Baslik = request.Baslik.Trim();
            ilan.Aciklama = request.Aciklama.Trim();
            ilan.Tur = effectiveTur;
            ilan.KategoriId = request.KategoriId;
            ilan.Yer = request.Yer.Trim();
            ilan.BulusmaTarihi = effectiveTur == "Sosyal" && request.BulusmaTarihi.HasValue
                ? request.BulusmaTarihi.Value.ToUniversalTime()
                : null;

            await db.SaveChangesAsync(ct);
            return new ListingOperationResult(true, ListingId: ilan.Id);
        }
        catch (Exception ex) when (IsWriteFailure(ex, ct))
        {
            logger.LogError(ex, "İlan güncellenirken veritabanı hatası oluştu: {ListingId}", id);
            return new ListingOperationResult(false, "İlan veritabanında güncellenemedi. Lütfen tekrar deneyin.", IsUnavailable: true);
        }
    }

    public async Task<ListingOperationResult> DeleteListingAsync(
        Guid id,
        Guid currentUserId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        try
        {
            await using var transaction = db.Database.IsNpgsql() ? await ListingPhotoFiles.BeginWriteAsync(db, id, ct) : null;
            var ilan = await db.Ilanlar
                .Include(i => i.Fotograflar)
                .Where(i => i.Id == id && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ListingOperationResult(false, "Silinmek istenen ilan bulunamadı.", IsNotFound: true);
            }

            if (ilan.SahipId != currentUserId)
            {
                return new ListingOperationResult(
                    false,
                    "Bu ilanı silme yetkiniz bulunmamaktadır (403 Forbidden). Yalnızca ilan sahibi silebilir.",
                    IsForbidden: true);
            }

            var photo = ilan.Fotograflar.SingleOrDefault();
            db.Ilanlar.Remove(ilan);
            await db.SaveChangesAsync(ct);
            await ListingPhotoFiles.DeleteIfManagedAsync(photoStorage, photo, ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return new ListingOperationResult(true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException or HttpRequestException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "İlan silinemedi: {ListingId}", id);
            return new ListingOperationResult(false, "İlan silinemedi. Lütfen tekrar deneyin.");
        }
    }

    public async Task<ListingOperationResult> SetLostFoundStatusAsync(Guid id, Guid ownerId, bool resolved, CancellationToken ct = default)
    {
        return (await LostFoundStatus.SetAsync(db, id, ownerId, resolved, ct)) switch
        {
            LostFoundStatusResult.Success => new ListingOperationResult(true, ListingId: id),
            LostFoundStatusResult.Forbidden => new ListingOperationResult(false, IsForbidden: true),
            LostFoundStatusResult.NotFound => new ListingOperationResult(false, IsNotFound: true),
            _ => new ListingOperationResult(false, resolved ? LostFoundStatus.IneligibleMessage : LostFoundStatus.ReopenIneligibleMessage)
        };
    }

    public async Task<ListingOperationResult> UpdateListingStatusAsync(
        Guid id,
        string yeniDurum,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var resolved = yeniDurum?.Trim() switch
        {
            var d when string.Equals(d, "Cozuldu", StringComparison.OrdinalIgnoreCase) => (bool?)true,
            var d when string.Equals(d, "Aktif", StringComparison.OrdinalIgnoreCase) => false,
            _ => null
        };

        if (!resolved.HasValue)
        {
            return new ListingOperationResult(false, "Geçersiz ilan durumu. Yalnızca 'Aktif' veya 'Çözüldü' seçilebilir.");
        }

        try
        {
            return await SetLostFoundStatusAsync(id, currentUserId, resolved.Value, ct);
        }
        catch (Exception ex) when (IsWriteFailure(ex, ct))
        {
            logger.LogError(ex, "İlan durumu güncellenemedi: {ListingId}", id);
            return new ListingOperationResult(false, "İlan durumu güncellenemedi. Lütfen tekrar deneyin.", IsUnavailable: true);
        }
    }

    public async Task<ListingOperationResult> SaveListingPhotoAsync(
        Guid listingId,
        IFormFile file,
        Guid currentUserId,
        bool replaceExisting = false,
        CancellationToken ct = default)
    {
        if (file is null || file.Length <= 0)
        {
            return new ListingOperationResult(false, "Tek bir fotoğraf dosyası seçin.");
        }

        if (file.Length > ListingPhotoFiles.MaxBytes)
        {
            return new ListingOperationResult(false, "Fotoğraf boyutu en fazla 5 MB olabilir.");
        }

        await using var stream = file.OpenReadStream();
        var extension = await ListingPhotoFiles.ReadExtensionAsync(stream, file.FileName, file.ContentType, ct);
        if (extension is null)
        {
            return new ListingOperationResult(false, "Geçerli bir JPEG, PNG veya WebP fotoğrafı yükleyin.");
        }

        try
        {
            await using var transaction = db.Database.IsNpgsql() ? await ListingPhotoFiles.BeginWriteAsync(db, listingId, ct) : null;
            var ilan = await db.Ilanlar
                .Include(i => i.Fotograflar)
                .Where(i => i.Id == listingId && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ListingOperationResult(false, "İlan bulunamadı.", IsNotFound: true);
            }

            if (ilan.SahipId != currentUserId)
            {
                return new ListingOperationResult(
                    false,
                    "Bu ilana fotoğraf yükleme yetkiniz bulunmamaktadır (403 Forbidden). Yalnızca ilan sahibi fotoğraf ekleyebilir.",
                    IsForbidden: true);
            }

            if (ilan.Tur is not ("Kayip" or "Buluntu"))
            {
                return new ListingOperationResult(false, "Fotoğraf yalnızca kayıp ve buluntu ilanlarına eklenebilir.");
            }

            var existingPhoto = ilan.Fotograflar.SingleOrDefault();
            if (existingPhoto is not null && !replaceExisting)
            {
                return new ListingOperationResult(false, "Bu ilana zaten bir fotoğraf eklenmiş. Yeni fotoğraf yüklemek için önce mevcut fotoğrafı kaldırın.");
            }

            if (photoStorage is null)
            {
                throw new InvalidOperationException("Supabase Storage yapılandırması eksik.");
            }

            if (existingPhoto is not null && replaceExisting)
            {
                db.IlanFotograflari.Remove(existingPhoto);
                await db.SaveChangesAsync(ct);
            }

            var newPhoto = new IlanFotografi
            {
                Id = Guid.NewGuid(),
                IlanId = listingId,
                YuklemeTarihi = _clock.GetUtcNow()
            };
            newPhoto.DosyaYolu = ListingPhotoFiles.Key(listingId, newPhoto.Id, extension);

            db.IlanFotograflari.Add(newPhoto);
            await db.SaveChangesAsync(ct);

            try
            {
                await photoStorage.UploadAsync(newPhoto.DosyaYolu, stream, ListingPhotoFiles.ContentType(extension)!, ct);
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or InvalidOperationException)
            {
                try { await photoStorage.DeleteAsync(newPhoto.DosyaYolu, CancellationToken.None); }
                catch { /* ignore cleanup error */ }

                if (transaction is null)
                {
                    db.IlanFotograflari.Remove(newPhoto);
                    if (existingPhoto is not null && replaceExisting)
                    {
                        db.IlanFotograflari.Add(existingPhoto);
                    }
                    await db.SaveChangesAsync(CancellationToken.None);
                }

                throw;
            }

            if (existingPhoto is not null && replaceExisting)
            {
                try { await ListingPhotoFiles.DeleteIfManagedAsync(photoStorage, existingPhoto, ct); }
                catch (Exception cleanupEx)
                {
                    logger.LogWarning(cleanupEx, "Eski ilan fotoğrafı Storage'dan temizlenemedi: {Path}", existingPhoto.DosyaYolu);
                }
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            return new ListingOperationResult(true, ListingId: listingId);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Supabase Storage", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(ex, "Fotoğraf yüklenemedi; Supabase Storage yapılandırması eksik: {ListingId}", listingId);
            return new ListingOperationResult(false, "Fotoğraf hizmeti şu anda kullanılamıyor. Biraz sonra tekrar deneyin veya fotoğrafsız devam edin.", IsUnavailable: true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException or HttpRequestException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "İlan fotoğrafı yüklenemedi: {ListingId}", listingId);
            return new ListingOperationResult(false, "Fotoğraf yüklenirken bir hata oluştu. Lütfen tekrar deneyin.", IsUnavailable: true);
        }
    }

    public async Task<ListingOperationResult> DeleteListingPhotoAsync(
        Guid listingId,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        try
        {
            await using var transaction = db.Database.IsNpgsql() ? await ListingPhotoFiles.BeginWriteAsync(db, listingId, ct) : null;
            var ilan = await db.Ilanlar
                .Include(i => i.Fotograflar)
                .Where(i => i.Id == listingId && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ListingOperationResult(false, "İlan bulunamadı.", IsNotFound: true);
            }

            if (ilan.SahipId != currentUserId)
            {
                return new ListingOperationResult(
                    false,
                    "Bu ilanın fotoğrafını silme yetkiniz bulunmamaktadır (403 Forbidden). Yalnızca ilan sahibi silebilir.",
                    IsForbidden: true);
            }

            var photo = ilan.Fotograflar.SingleOrDefault();
            if (photo is null)
            {
                return new ListingOperationResult(true, ListingId: listingId);
            }

            db.IlanFotograflari.Remove(photo);
            await db.SaveChangesAsync(ct);
            await ListingPhotoFiles.DeleteIfManagedAsync(photoStorage, photo, ct);

            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            return new ListingOperationResult(true, ListingId: listingId);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException or HttpRequestException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "İlan fotoğrafı silinemedi: {ListingId}", listingId);
            return new ListingOperationResult(false, "Fotoğraf silinemedi. Lütfen tekrar deneyin.", IsUnavailable: true);
        }
    }

    public async Task<ParticipationOperationResult> JoinListingAsync(
        Guid listingId,
        Guid userId,
        string userDisplayName = "Kampüs Öğrencisi",
        string userEmail = "ogrenci@ankara.edu.tr",
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            return new ParticipationOperationResult(false, "Geçerli bir kullanıcı oturumu gereklidir.");
        }

        try
        {
            var ilan = await db.Ilanlar
                .AsNoTracking()
                .Where(i => i.Id == listingId && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ParticipationOperationResult(false, "Buluşma ilanı bulunamadı.", IsNotFound: true);
            }

            if (ilan.Tur != "Sosyal")
            {
                return new ParticipationOperationResult(false, "Yalnızca sosyal buluşma ilanlarına katılım sağlanabilir.");
            }

            if (ilan.Durum != "Aktif")
            {
                return new ParticipationOperationResult(false, "Bu buluşma ilanı artık aktif değil.");
            }

            if (!ilan.BulusmaTarihi.HasValue || ilan.BulusmaTarihi.Value <= _clock.GetUtcNow())
            {
                return new ParticipationOperationResult(false, "Süresi geçmiş buluşmalara katılım sağlanamaz.");
            }

            if (await db.Katilimlar.AnyAsync(k => k.IlanId == listingId && k.ProfilId == userId, ct))
            {
                var currentCount = await db.Katilimlar.CountAsync(k => k.IlanId == listingId, ct);
                return new ParticipationOperationResult(
                    false,
                    "Bu buluşmaya zaten katılıyorsunuz.",
                    IsConflict: true,
                    IsJoined: true,
                    ParticipantCount: currentCount);
            }

            await EnsureProfileExistsAsync(userId, userDisplayName, userEmail, ct);

            db.Katilimlar.Add(new Katilim
            {
                Id = Guid.NewGuid(),
                IlanId = listingId,
                ProfilId = userId,
                KatilimTarihi = _clock.GetUtcNow()
            });

            await db.SaveChangesAsync(ct);

            var updatedCount = await db.Katilimlar.CountAsync(k => k.IlanId == listingId, ct);
            return new ParticipationOperationResult(true, IsJoined: true, ParticipantCount: updatedCount);
        }
        catch (DbUpdateException ex)
        {
            db.ChangeTracker.Clear();
            if (await db.Katilimlar.AnyAsync(k => k.IlanId == listingId && k.ProfilId == userId, ct))
            {
                var currentCount = await db.Katilimlar.CountAsync(k => k.IlanId == listingId, ct);
                return new ParticipationOperationResult(
                    false,
                    "Bu buluşmaya zaten katılıyorsunuz.",
                    IsConflict: true,
                    IsJoined: true,
                    ParticipantCount: currentCount);
            }

            logger.LogError(ex, "Buluşmaya katılım kaydedilirken veritabanı hatası oluştu: {ListingId}", listingId);
            return new ParticipationOperationResult(false, "Katılım işlemi kaydedilemedi. Lütfen tekrar deneyin.");
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Buluşmaya katılım sırasında veritabanı hatası oluştu: {ListingId}", listingId);
            return new ParticipationOperationResult(false, "Katılım işlemi kaydedilemedi. Lütfen bağlantınızı kontrol edin.");
        }
    }

    public async Task<ParticipationOperationResult> LeaveListingAsync(
        Guid listingId,
        Guid userId,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            return new ParticipationOperationResult(false, "Geçerli bir kullanıcı oturumu gereklidir.");
        }

        try
        {
            var ilan = await db.Ilanlar
                .AsNoTracking()
                .Where(i => i.Id == listingId && i.Durum != "Gizli")
                .FirstOrDefaultAsync(ct);

            if (ilan is null)
            {
                return new ParticipationOperationResult(false, "Buluşma ilanı bulunamadı.", IsNotFound: true);
            }

            if (ilan.Tur != "Sosyal")
            {
                return new ParticipationOperationResult(false, "Yalnızca sosyal buluşma ilanlarından ayrılabilirsiniz.");
            }

            var existing = await db.Katilimlar
                .Where(k => k.IlanId == listingId && k.ProfilId == userId)
                .FirstOrDefaultAsync(ct);

            if (existing is null)
            {
                var currentCount = await db.Katilimlar.CountAsync(k => k.IlanId == listingId, ct);
                return new ParticipationOperationResult(
                    false,
                    "Bu buluşmaya aktif bir katılımınız bulunmuyor.",
                    IsJoined: false,
                    ParticipantCount: currentCount);
            }

            db.Katilimlar.Remove(existing);
            await db.SaveChangesAsync(ct);

            var updatedCount = await db.Katilimlar.CountAsync(k => k.IlanId == listingId, ct);
            return new ParticipationOperationResult(true, IsJoined: false, ParticipantCount: updatedCount);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Buluşmadan ayrılma sırasında veritabanı hatası oluştu: {ListingId}", listingId);
            return new ParticipationOperationResult(false, "Katılım geri alınamadı. Lütfen tekrar deneyin.");
        }
    }

    private async Task EnsureProfileExistsAsync(Guid userId, string userDisplayName, string userEmail, CancellationToken ct)
    {
        if (await db.Profiller.AnyAsync(p => p.Id == userId, ct))
        {
            return;
        }

        var role = userEmail.Contains("admin", StringComparison.OrdinalIgnoreCase) || userDisplayName.Contains("Yönetici", StringComparison.OrdinalIgnoreCase)
            ? AppRoles.Administrator
            : AppRoles.Student;

        var safeName = string.IsNullOrWhiteSpace(userDisplayName) ? "Kampüs Öğrencisi" : userDisplayName.Trim();
        try
        {
            if (db.Database.IsNpgsql())
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "Profiller" ("Id", "AdSoyad", "Rol", "OlusturulmaTarihi")
                    VALUES ({userId}, {safeName}, {role}, {_clock.GetUtcNow()})
                    ON CONFLICT ("Id") DO NOTHING
                """, ct);
            }
            else
            {
                db.Profiller.Add(new Profil
                {
                    Id = userId,
                    AdSoyad = safeName,
                    Rol = role,
                    OlusturulmaTarihi = _clock.GetUtcNow()
                });
                await db.SaveChangesAsync(ct);
            }
        }
        catch (Exception pEx) when (pEx is not OperationCanceledException)
        {
            logger.LogWarning(pEx, "Profil otomatik oluşturulurken hata oluştu.");
        }
    }

}
