using System.Data.Common;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using FixCampus.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FixCampus.Web.Services;

public interface IAdminPanelService
{
    Task<AdminPanelViewModel> GetDashboardAsync(
        string? complaintStatus = "Bekliyor",
        string? categoryTur = null,
        CancellationToken ct = default);

    Task<AdminOperationResult> ReviewComplaintAsync(
        Guid complaintId,
        bool hideListing,
        CancellationToken ct = default);

    Task<AdminOperationResult> AddCategoryAsync(
        string ad,
        string tur,
        CancellationToken ct = default);

    Task<AdminOperationResult> UpdateCategoryAsync(
        Guid id,
        string ad,
        string tur,
        CancellationToken ct = default);

    Task<AdminOperationResult> DeleteCategoryAsync(
        Guid id,
        CancellationToken ct = default);
}

public sealed class AdminPanelService(
    FixCampusDbContext db,
    ILogger<AdminPanelService> logger) : IAdminPanelService
{
    private static readonly string[] AllowedTypes = ["Sosyal", "Kayip", "Buluntu"];

    public async Task<AdminPanelViewModel> GetDashboardAsync(
        string? complaintStatus = "Bekliyor",
        string? categoryTur = null,
        CancellationToken ct = default)
    {
        var normalizedStatus = NormalizeComplaintStatus(complaintStatus);
        var normalizedCategoryTur = NormalizeOptionalType(categoryTur);

        var totalVisibleListings = await db.Ilanlar.AsNoTracking()
            .CountAsync(x => x.Durum != "Gizli", ct);
        var activeSocialCount = await db.Ilanlar.AsNoTracking()
            .CountAsync(x => x.Tur == "Sosyal" && x.Durum == "Aktif", ct);
        var lostFoundCount = await db.Ilanlar.AsNoTracking()
            .CountAsync(x => (x.Tur == "Kayip" || x.Tur == "Buluntu") && x.Durum != "Gizli", ct);
        var hiddenListingsCount = await db.Ilanlar.AsNoTracking()
            .CountAsync(x => x.Durum == "Gizli", ct);
        var pendingComplaintsCount = await db.Sikayetler.AsNoTracking()
            .CountAsync(x => x.Durum == "Bekliyor", ct);
        var reviewedComplaintsCount = await db.Sikayetler.AsNoTracking()
            .CountAsync(x => x.Durum == "Incelendi", ct);
        var totalCategoriesCount = await db.Kategoriler.AsNoTracking().CountAsync(ct);

        var complaintsQuery = db.Sikayetler.AsNoTracking();
        if (normalizedStatus is "Bekliyor" or "Incelendi")
        {
            complaintsQuery = complaintsQuery.Where(x => x.Durum == normalizedStatus);
        }

        var orderedComplaints = normalizedStatus == "Bekliyor"
            ? complaintsQuery.OrderBy(x => x.OlusturulmaTarihi)
            : complaintsQuery.OrderByDescending(x => x.OlusturulmaTarihi);

        var complaints = await orderedComplaints
            .Select(x => new AdminComplaintItemViewModel(
                x.Id,
                x.IlanId,
                x.Ilan.Baslik,
                x.Ilan.Tur,
                x.Ilan.Durum,
                x.Ilan.Sahip.AdSoyad,
                x.Bildiren.AdSoyad,
                x.Neden,
                x.Durum,
                x.OlusturulmaTarihi))
            .ToListAsync(ct);

        var categoriesQuery = db.Kategoriler.AsNoTracking();
        if (!string.IsNullOrEmpty(normalizedCategoryTur))
        {
            categoriesQuery = categoriesQuery.Where(x => x.Tur == normalizedCategoryTur);
        }

        var categories = await categoriesQuery
            .OrderBy(x => x.Tur)
            .ThenBy(x => x.Ad)
            .Select(x => new AdminCategoryItemViewModel(
                x.Id,
                x.Ad,
                x.Tur,
                x.Ilanlar.Count()))
            .ToListAsync(ct);

        return new AdminPanelViewModel
        {
            TotalVisibleListings = totalVisibleListings,
            ActiveSocialCount = activeSocialCount,
            LostFoundCount = lostFoundCount,
            HiddenListingsCount = hiddenListingsCount,
            PendingComplaintsCount = pendingComplaintsCount,
            ReviewedComplaintsCount = reviewedComplaintsCount,
            TotalCategoriesCount = totalCategoriesCount,
            SelectedComplaintStatus = normalizedStatus,
            SelectedCategoryTur = normalizedCategoryTur,
            Complaints = complaints,
            Categories = categories
        };
    }

    public async Task<AdminOperationResult> ReviewComplaintAsync(
        Guid complaintId,
        bool hideListing,
        CancellationToken ct = default)
    {
        if (complaintId == Guid.Empty)
        {
            return new AdminOperationResult(false, "Geçersiz şikâyet kimliği.");
        }

        try
        {
            var complaint = await db.Sikayetler
                .Include(x => x.Ilan)
                .SingleOrDefaultAsync(x => x.Id == complaintId, ct);

            if (complaint is null)
            {
                return new AdminOperationResult(false, "Şikâyet bulunamadı.", IsNotFound: true);
            }

            if (complaint.Durum != "Bekliyor")
            {
                return new AdminOperationResult(false, "Bu şikâyet daha önce incelenmiş.", IsConflict: true);
            }

            complaint.Durum = "Incelendi";
            if (hideListing)
            {
                complaint.Ilan.Durum = "Gizli";
            }

            await db.SaveChangesAsync(ct);

            var title = complaint.Ilan.Baslik;
            var message = hideListing
                ? $"'{title}' başlıklı ilan gizlendi ve bildirim incelendi olarak kapatıldı."
                : $"'{title}' başlıklı ilan yayında bırakıldı ve bildirim incelendi olarak kapatıldı.";

            return new AdminOperationResult(true, message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new AdminOperationResult(
                false,
                "İlan veya şikâyet başka bir işlemde değişti. Listeyi yenileyip tekrar deneyin.",
                IsConflict: true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Şikâyet incelenirken veritabanı hatası oluştu: {ComplaintId}", complaintId);
            return new AdminOperationResult(false, "Şikâyet işlemi kaydedilemedi. Bağlantınızı kontrol edip tekrar deneyin.");
        }
    }

    public async Task<AdminOperationResult> AddCategoryAsync(
        string ad,
        string tur,
        CancellationToken ct = default)
    {
        var validationError = ValidateCategoryInput(ad, tur, out var trimmedAd, out var normalizedTur);
        if (validationError is not null)
        {
            return new AdminOperationResult(false, validationError);
        }

        try
        {
            var normalizedLower = Controllers.Api.CategoriesController.NormalizeCategoryName(trimmedAd);
            var exists = await db.Kategoriler.AsNoTracking()
                .AnyAsync(x => x.Tur == normalizedTur && x.Ad.Replace("İ", "i").Replace("I", "ı").ToLower() == normalizedLower, ct);
            if (exists)
            {
                return new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true);
            }

            var category = new Kategori
            {
                Id = Guid.NewGuid(),
                Ad = trimmedAd,
                Tur = normalizedTur
            };
            db.Kategoriler.Add(category);
            await db.SaveChangesAsync(ct);

            return new AdminOperationResult(true, $"'{trimmedAd}' ({FormatTypeLabel(normalizedTur)}) kategorisi başarıyla eklendi.");
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Kategori eklenirken veritabanı hatası oluştu: {CategoryName}", trimmedAd);
            return new AdminOperationResult(false, "Kategori eklenemedi. Bağlantınızı kontrol edip tekrar deneyin.");
        }
    }

    public async Task<AdminOperationResult> UpdateCategoryAsync(
        Guid id,
        string ad,
        string tur,
        CancellationToken ct = default)
    {
        if (id == Guid.Empty)
        {
            return new AdminOperationResult(false, "Geçersiz kategori kimliği.");
        }

        var validationError = ValidateCategoryInput(ad, tur, out var trimmedAd, out var normalizedTur);
        if (validationError is not null)
        {
            return new AdminOperationResult(false, validationError);
        }

        try
        {
            var category = await db.Kategoriler.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (category is null)
            {
                return new AdminOperationResult(false, "Kategori bulunamadı.", IsNotFound: true);
            }

            if (category.Tur != normalizedTur && await db.Ilanlar.AnyAsync(x => x.KategoriId == id, ct))
            {
                return new AdminOperationResult(false, "İlanı bulunan kategorinin türü değiştirilemez.", IsConflict: true);
            }

            var normalizedLower = Controllers.Api.CategoriesController.NormalizeCategoryName(trimmedAd);
            var duplicate = await db.Kategoriler.AsNoTracking()
                .AnyAsync(x => x.Id != id && x.Tur == normalizedTur && x.Ad.Replace("İ", "i").Replace("I", "ı").ToLower() == normalizedLower, ct);
            if (duplicate)
            {
                return new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true);
            }

            category.Ad = trimmedAd;
            category.Tur = normalizedTur;
            await db.SaveChangesAsync(ct);

            return new AdminOperationResult(true, $"'{trimmedAd}' kategorisi başarıyla güncellendi.");
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Kategori güncellenirken veritabanı hatası oluştu: {CategoryId}", id);
            return new AdminOperationResult(false, "Kategori güncellenemedi. Bağlantınızı kontrol edip tekrar deneyin.");
        }
    }

    public async Task<AdminOperationResult> DeleteCategoryAsync(
        Guid id,
        CancellationToken ct = default)
    {
        if (id == Guid.Empty)
        {
            return new AdminOperationResult(false, "Geçersiz kategori kimliği.");
        }

        try
        {
            var category = await db.Kategoriler.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (category is null)
            {
                return new AdminOperationResult(false, "Kategori bulunamadı.", IsNotFound: true);
            }

            if (await db.Ilanlar.AnyAsync(x => x.KategoriId == id, ct))
            {
                return new AdminOperationResult(false, "İlanı bulunan kategori silinemez.", IsConflict: true);
            }

            var deletedName = category.Ad;
            db.Kategoriler.Remove(category);
            await db.SaveChangesAsync(ct);

            return new AdminOperationResult(true, $"'{deletedName}' kategorisi kalıcı olarak silindi.");
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            return new AdminOperationResult(false, "İlanı bulunan kategori silinemez.", IsConflict: true);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Kategori silinirken veritabanı hatası oluştu: {CategoryId}", id);
            return new AdminOperationResult(false, "Kategori silinemedi. Bağlantınızı kontrol edip tekrar deneyin.");
        }
    }

    private static string? ValidateCategoryInput(
        string? ad,
        string? tur,
        out string trimmedAd,
        out string normalizedTur)
    {
        trimmedAd = (ad ?? string.Empty).Trim();
        normalizedTur = (tur ?? string.Empty).Trim();

        if (trimmedAd.Length < 2 || trimmedAd.Length > 80)
        {
            return "Kategori adı 2–80 karakter olmalıdır.";
        }

        if (!AllowedTypes.Contains(normalizedTur, StringComparer.Ordinal))
        {
            return "Kategori türü Sosyal, Kayip veya Buluntu olmalıdır.";
        }

        return null;
    }

    private static string NormalizeComplaintStatus(string? status) =>
        status?.Trim() switch
        {
            var s when string.Equals(s, "Incelendi", StringComparison.OrdinalIgnoreCase) => "Incelendi",
            var s when string.Equals(s, "Tumu", StringComparison.OrdinalIgnoreCase) => "Tumu",
            _ => "Bekliyor"
        };

    private static string? NormalizeOptionalType(string? tur) =>
        tur?.Trim() switch
        {
            var t when string.Equals(t, "Sosyal", StringComparison.OrdinalIgnoreCase) => "Sosyal",
            var t when string.Equals(t, "Kayip", StringComparison.OrdinalIgnoreCase) => "Kayip",
            var t when string.Equals(t, "Buluntu", StringComparison.OrdinalIgnoreCase) => "Buluntu",
            _ => null
        };

    private static string FormatTypeLabel(string tur) => tur switch
    {
        "Sosyal" => "Sosyal Radar",
        "Kayip" => "Kayıp Eşya",
        "Buluntu" => "Buluntu Eşya",
        _ => tur
    };

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
