using System.Data.Common;
using System.Security.Claims;
using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Models;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers;

[Authorize]
public sealed class IlanlarController(
    IListingService listingService,
    ILogger<IlanlarController> logger,
    TimeProvider? clock = null) : Controller
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly string[] ListingTypes = ["Sosyal", "Kayip", "Buluntu"];

    private static string? NormalizeType(string? type) =>
        Array.Find(ListingTypes, value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase));

    // GET: /Ilanlar
    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] string? tur,
        [FromQuery] Guid? kategoriId,
        [FromQuery] string? q,
        [FromQuery] int sayfa = 1,
        [FromQuery] string? durum = null,
        [FromQuery] bool kayipBuluntu = false,
        CancellationToken ct = default)
    {
        var normalizedDurum = durum?.Trim() switch
        {
            var d when string.Equals(d, "Aktif", StringComparison.OrdinalIgnoreCase) => "Aktif",
            var d when string.Equals(d, "Cozuldu", StringComparison.OrdinalIgnoreCase) => "Cozuldu",
            _ => null
        };

        var effectiveTur = kayipBuluntu ? null : NormalizeType(tur);
        if (!ModelState.IsValid || (!kayipBuluntu && !string.IsNullOrWhiteSpace(tur) && effectiveTur is null))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(new ListingListViewModel
            {
                ErrorMessage = "Arama filtresi geçersiz. Filtreleri temizleyip aramayı tekrar deneyin.",
                SearchQuery = q
            });
        }

        try
        {
            var paged = await listingService.GetListingsAsync(
                effectiveTur,
                kategoriId,
                q,
                sayfa,
                12,
                GetCurrentUserId(),
                lostFoundOnly: kayipBuluntu,
                durum: normalizedDurum,
                ct);
            var categories = await listingService.GetCategoriesAsync(effectiveTur, ct);
            if (kayipBuluntu)
            {
                categories = categories.Where(c => c.Tur is "Kayip" or "Buluntu").ToList();
            }

            var vm = new ListingListViewModel
            {
                PagedListings = paged,
                Categories = categories,
                SelectedTur = effectiveTur,
                SelectedKategoriId = kategoriId,
                SearchQuery = q,
                SelectedDurum = normalizedDurum,
                LostFoundOnly = kayipBuluntu
            };

            return View(vm);
        }
        catch (Exception ex) when (IsLoadFailure(ex, ct))
        {
            logger.LogError(ex, "İlan listesi yüklenirken veritabanı hatası oluştu.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(new ListingListViewModel
            {
                ErrorMessage = "İlanlar yüklenemedi. Bağlantınızı kontrol edip tekrar deneyin.",
                RetryPage = sayfa,
                SelectedTur = effectiveTur,
                SelectedKategoriId = kategoriId,
                SearchQuery = q,
                SelectedDurum = normalizedDurum,
                LostFoundOnly = kayipBuluntu
            });
        }
    }

    // GET: /Ilanlar/Detay/{id}
    [HttpGet]
    public async Task<IActionResult> Detay(Guid id, CancellationToken ct = default)
    {
        var currentUserId = GetCurrentUserId();
        var isAdmin = IsAdmin();

        var detail = await listingService.GetListingByIdAsync(id, currentUserId, isAdmin, ct);
        if (detail is null)
        {
            return NotFound();
        }

        return View(detail);
    }

    // GET: /Ilanlar/Benim
    [HttpGet]
    public async Task<IActionResult> Benim([FromQuery] string? tur = null, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return Challenge();
        }

        var selectedType = NormalizeType(tur);
        if (!string.IsNullOrWhiteSpace(tur) && selectedType is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(new MyListingsViewModel
            {
                ErrorMessage = "Geçersiz ilan türü. Filtreyi kaldırıp tüm ilanlarınızı görmek için tekrar deneyin."
            });
        }

        try
        {
            var allUserListings = await listingService.GetUserListingsAsync(userId.Value, null, ct);
            var normalizedTur = selectedType;
            var filtered = normalizedTur is null
                ? allUserListings
                : allUserListings.Where(x => string.Equals(x.Tur, normalizedTur, StringComparison.OrdinalIgnoreCase)).ToList();

            var vm = new MyListingsViewModel
            {
                Listings = filtered,
                SelectedTur = normalizedTur,
                TotalCount = allUserListings.Count,
                SocialCount = allUserListings.Count(x => x.Tur == "Sosyal"),
                LostFoundCount = allUserListings.Count(x => x.Tur is "Kayip" or "Buluntu"),
                SolvedCount = allUserListings.Count(x => x.Durum == "Cozuldu")
            };

            return View(vm);
        }
        catch (Exception ex) when (IsLoadFailure(ex, ct))
        {
            logger.LogError(ex, "Kullanıcı ilanları yüklenirken veritabanı hatası oluştu.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(new MyListingsViewModel
            {
                SelectedTur = selectedType,
                ErrorMessage = "İlanlarınız yüklenemedi. Bağlantınızı kontrol edip tekrar deneyin."
            });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Cozuldu(Guid id, string? tur, bool detay, CancellationToken ct) =>
        SetLostFoundStatus(id, tur, detay, true, ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Aktif(Guid id, string? tur, bool detay, CancellationToken ct) =>
        SetLostFoundStatus(id, tur, detay, false, ct);

    private async Task<IActionResult> SetLostFoundStatus(Guid id, string? tur, bool detay, bool resolved, CancellationToken ct)
    {
        var ownerId = GetCurrentUserId();
        if (!ownerId.HasValue || ownerId.Value == Guid.Empty) return Challenge();

        try
        {
            var result = await listingService.SetLostFoundStatusAsync(id, ownerId.Value, resolved, ct);
            if (result.IsNotFound) return NotFound();
            if (result.IsForbidden) return Forbid();
            TempData[result.Success ? "ResolveSuccess" : "ResolveError"] =
                result.Success
                    ? (resolved ? "İlan çözüldü olarak işaretlendi." : "İlan yeniden aktif edildi.")
                    : result.ErrorMessage;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "İlan durumu eşzamanlı olarak değişti: {ListingId}", id);
            TempData["ResolveError"] = "İlan değişti. Güncel durumu kontrol edip tekrar deneyin.";
        }
        catch (Exception ex) when (IsLoadFailure(ex, ct))
        {
            logger.LogError(ex, "İlan durumu kaydedilemedi: {ListingId}", id);
            TempData["ResolveError"] = "İlan durumu kaydedilemedi. Tekrar deneyin.";
        }

        return detay
            ? RedirectToAction(nameof(Detay), new { id })
            : RedirectToAction(nameof(Benim), new { tur });
    }

    // GET: /Ilanlar/Yeni
    [HttpGet]
    public async Task<IActionResult> Yeni([FromQuery] string? tur = "Sosyal", CancellationToken ct = default)
    {
        var selectedTur = NormalizeType(tur) ?? "Sosyal";
        var categories = await SafeGetCategoriesAsync(null, ct);
        var defaultCat = categories.FirstOrDefault(c => c.Tur == selectedTur)?.Id ?? Guid.Empty;
        var defaultMeeting = selectedTur == "Sosyal"
            ? _clock.GetUtcNow().ToLocalTime().DateTime.AddDays(1).Date.AddHours(14)
            : (DateTime?)null;

        var vm = new ListingFormViewModel
        {
            Tur = selectedTur,
            KategoriId = defaultCat,
            BulusmaZamani = defaultMeeting,
            BulusmaTarihiGun = defaultMeeting?.Date,
            BulusmaSaati = defaultMeeting?.TimeOfDay,
            Categories = categories
        };

        return View(vm);
    }

    // POST: /Ilanlar/Yeni
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(ListingPhotoFiles.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ListingPhotoFiles.MaxRequestBytes)]
    public async Task<IActionResult> Yeni(ListingFormViewModel model, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue)
        {
            return Challenge();
        }

        var bulusmaTarihi = ValidateAndConvertMeetingDate(model);
        await ValidateUploadedPhotoAsync(model.Fotograf, model.Tur, ct);

        if (!ModelState.IsValid)
        {
            return await FormErrorAsync(model, ct);
        }

        var request = new CreateListingRequest(
            model.Baslik,
            model.Aciklama,
            model.Tur,
            model.KategoriId,
            model.Yer,
            bulusmaTarihi);

        var userName = User.Identity?.Name ?? "Kampüs Öğrencisi";
        var userEmail = User.FindFirstValue(ClaimTypes.Email) ?? "ogrenci@ankara.edu.tr";

        var result = await listingService.CreateListingAsync(request, userId.Value, userName, userEmail, ct);
        if (!result.Success || !result.ListingId.HasValue)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "İlan kaydedilemedi.");
            return await FormErrorAsync(model, ct, result);
        }

        if (model.Fotograf is not null)
        {
            var photoResult = await listingService.SaveListingPhotoAsync(
                result.ListingId.Value,
                model.Fotograf,
                userId.Value,
                replaceExisting: false,
                ct);

            if (!photoResult.Success)
            {
                var rollback = await listingService.DeleteListingAsync(result.ListingId.Value, userId.Value, false, CancellationToken.None);
                if (!rollback.Success && !rollback.IsNotFound)
                {
                    TempData["ErrorMessage"] = "Fotoğraf yüklenemedi ve ilan geri alınamadı. Yeni ilan oluşturmadan önce ilanlarınızı kontrol edin.";
                    return RedirectToAction(nameof(Benim));
                }
                ModelState.AddModelError(nameof(model.Fotograf), photoResult.ErrorMessage ?? "Fotoğraf yüklenemedi.");
                return await FormErrorAsync(model, ct, photoResult);
            }
        }

        TempData["SuccessMessage"] = model.Fotograf is not null
            ? "İlanınız ve fotoğrafı başarıyla yayınlandı!"
            : "İlanınız başarıyla yayınlandı!";
        return RedirectToAction(nameof(Detay), new { id = result.ListingId });
    }

    // GET: /Ilanlar/Duzenle/{id}
    [HttpGet]
    public async Task<IActionResult> Duzenle(Guid id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue)
        {
            return Challenge();
        }

        var listing = await listingService.GetListingByIdAsync(id, userId, IsAdmin(), ct);
        if (listing is null)
        {
            return NotFound();
        }

        if (!listing.IsOwner)
        {
            return Forbid();
        }

        var categories = await SafeGetCategoriesAsync(null, ct);
        var localMeeting = listing.BulusmaTarihi?.ToLocalTime().DateTime;
        var vm = new ListingEditViewModel
        {
            Id = listing.Id,
            Baslik = listing.Baslik,
            Aciklama = listing.Aciklama,
            Tur = listing.Tur,
            Durum = listing.Durum,
            KategoriId = listing.KategoriId,
            Yer = listing.Yer,
            BulusmaZamani = localMeeting,
            BulusmaTarihiGun = localMeeting?.Date,
            BulusmaSaati = localMeeting?.TimeOfDay,
            MevcutFotografUrl = listing.Fotograflar.FirstOrDefault(),
            Categories = categories
        };

        return View(vm);
    }

    // POST: /Ilanlar/Duzenle/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(ListingPhotoFiles.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ListingPhotoFiles.MaxRequestBytes)]
    public async Task<IActionResult> Duzenle(Guid id, ListingEditViewModel model, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue)
        {
            return Challenge();
        }

        model.Id = id;
        ListingDetailResponse? existing;
        try
        {
            existing = await listingService.GetListingByIdAsync(id, userId, IsAdmin(), ct);
        }
        catch (Exception ex) when (IsLoadFailure(ex, ct))
        {
            logger.LogWarning(ex, "Düzenlenecek ilan okunamadı: {ListingId}", id);
            ModelState.AddModelError(string.Empty, "İlanın güncel bilgilerine ulaşılamadı. Değişiklikler kaydedilmedi. Tekrar deneyin.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return await FormErrorAsync(model, ct);
        }
        if (existing is null)
        {
            return NotFound();
        }

        if (!existing.IsOwner)
        {
            return Forbid();
        }

        if (!string.IsNullOrWhiteSpace(model.Tur) && model.Tur != existing.Tur)
            ModelState.AddModelError(string.Empty, "İlan türü değiştirilemez. Bilgileri kontrol edin.");
        model.Tur = existing.Tur;
        ModelState.Remove(nameof(model.Tur));
        if (existing.Tur is "Kayip" or "Buluntu" && model.Durum is not ("Aktif" or "Cozuldu"))
            ModelState.AddModelError(nameof(model.Durum), "Aktif veya çözüldü durumlarından birini seçin.");

        model.MevcutFotografUrl = existing.Fotograflar.FirstOrDefault();

        var bulusmaTarihi = ValidateAndConvertMeetingDate(model);
        await ValidateUploadedPhotoAsync(model.Fotograf, model.Tur, ct);

        if (!ModelState.IsValid)
        {
            return await FormErrorAsync(model, ct);
        }

        var request = new UpdateListingRequest(
            model.Baslik,
            model.Aciklama,
            model.KategoriId,
            model.Yer,
            bulusmaTarihi,
            model.Tur);

        var result = await listingService.UpdateListingAsync(id, request, userId.Value, IsAdmin(), ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (result.IsForbidden)
        {
            return Forbid();
        }

        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Güncelleme başarısız oldu.");
            return await FormErrorAsync(model, ct, result);
        }

        if (existing.Tur is "Kayip" or "Buluntu" &&
            !string.IsNullOrWhiteSpace(model.Durum) &&
            model.Durum is "Aktif" or "Cozuldu" &&
            !string.Equals(model.Durum, existing.Durum, StringComparison.Ordinal))
        {
            var statusRes = await listingService.UpdateListingStatusAsync(id, model.Durum, userId.Value, ct);
            if (!statusRes.Success)
            {
                ModelState.AddModelError(nameof(model.Durum), statusRes.ErrorMessage ?? "İlan durumu güncellenemedi.");
                ModelState.AddModelError(string.Empty, "İlan metni kaydedildi. Tamamlanamayan işlemi aşağıda kontrol edin.");
                return await FormErrorAsync(model, ct, statusRes);
            }
        }

        if (model.Fotograf is not null)
        {
            var photoRes = await listingService.SaveListingPhotoAsync(id, model.Fotograf, userId.Value, replaceExisting: true, ct);
            if (!photoRes.Success)
            {
                ModelState.AddModelError(nameof(model.Fotograf), photoRes.ErrorMessage ?? "Fotoğraf güncellenemedi.");
                ModelState.AddModelError(string.Empty, "İlan metni kaydedildi. Tamamlanamayan işlemi aşağıda kontrol edin.");
                return await FormErrorAsync(model, ct, photoRes);
            }
        }
        else if (model.FotografiKaldir && existing.Fotograflar.Count > 0)
        {
            var delPhotoRes = await listingService.DeleteListingPhotoAsync(id, userId.Value, ct);
            if (!delPhotoRes.Success)
            {
                ModelState.AddModelError(nameof(model.Fotograf), delPhotoRes.ErrorMessage ?? "Fotoğraf kaldırılamadı.");
                ModelState.AddModelError(string.Empty, "İlan metni kaydedildi. Tamamlanamayan işlemi aşağıda kontrol edin.");
                return await FormErrorAsync(model, ct, delPhotoRes);
            }
        }

        TempData["SuccessMessage"] = "İlan bilgileri başarıyla güncellendi.";
        return RedirectToAction(nameof(Detay), new { id });
    }

    // POST: /Ilanlar/DurumGuncelle/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DurumGuncelle(
        Guid id,
        [FromForm] string durum,
        [FromForm] string? returnAction = null,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return Challenge();
        }

        var result = await listingService.UpdateListingStatusAsync(id, durum, userId.Value, ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (result.IsForbidden)
        {
            return Forbid();
        }

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "İlan durumu güncellenemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = string.Equals(durum?.Trim(), "Cozuldu", StringComparison.OrdinalIgnoreCase)
                ? "İlan 'Çözüldü (Sahibine Ulaştı)' olarak işaretlendi!"
                : "İlan tekrar 'Aktif' durumuna alındı.";
        }

        if (string.Equals(returnAction, nameof(Benim), StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(nameof(Benim));
        }

        return RedirectToAction(nameof(Detay), new { id });
    }

    // POST: /Ilanlar/FotografSil/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FotografSil(Guid id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return Challenge();
        }

        var result = await listingService.DeleteListingPhotoAsync(id, userId.Value, ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (result.IsForbidden)
        {
            return Forbid();
        }

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "Fotoğraf silinemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = "İlan fotoğrafı başarıyla kaldırıldı.";
        }

        return RedirectToAction(nameof(Detay), new { id });
    }

    // POST: /Ilanlar/Sil/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Sil(Guid id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue)
        {
            return Challenge();
        }

        var result = await listingService.DeleteListingAsync(id, userId.Value, IsAdmin(), ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (result.IsForbidden)
        {
            return Forbid();
        }

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "Silme işlemi başarısız oldu.";
            return RedirectToAction(nameof(Detay), new { id });
        }

        TempData["SuccessMessage"] = "İlan kalıcı olarak silindi.";
        return RedirectToAction(nameof(Benim));
    }

    // POST: /Ilanlar/Katil/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Katil(Guid id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return Challenge();
        }

        var userName = User.Identity?.Name ?? "Kampüs Öğrencisi";
        var userEmail = User.FindFirstValue(ClaimTypes.Email) ?? "ogrenci@ankara.edu.tr";

        var result = await listingService.JoinListingAsync(id, userId.Value, userName, userEmail, ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "Buluşmaya katılım işlemi tamamlanamadı.";
            return RedirectToAction(nameof(Detay), new { id });
        }

        TempData["SuccessMessage"] = "Buluşmaya katılımınız ('Geliyorum') kaydedildi!";
        return RedirectToAction(nameof(Detay), new { id });
    }

    // POST: /Ilanlar/Ayril/{id}
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ayril(Guid id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return Challenge();
        }

        var result = await listingService.LeaveListingAsync(id, userId.Value, ct);
        if (result.IsNotFound)
        {
            return NotFound();
        }

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "Katılım geri alınamadı.";
            return RedirectToAction(nameof(Detay), new { id });
        }

        TempData["SuccessMessage"] = "Buluşma katılımınız geri alındı.";
        return RedirectToAction(nameof(Detay), new { id });
    }

    // GET: /Ilanlar/Kategoriler?tur=Sosyal
    [HttpGet]
    public async Task<IActionResult> Kategoriler([FromQuery] string? tur = null, CancellationToken ct = default)
    {
        var selectedType = NormalizeType(tur);
        if (!string.IsNullOrWhiteSpace(tur) && selectedType is null)
            return BadRequest();
        var items = await SafeGetCategoriesAsync(selectedType, ct);
        return Response.StatusCode == StatusCodes.Status503ServiceUnavailable
            ? StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Json(items);
    }

    private async Task ValidateUploadedPhotoAsync(IFormFile? file, string? tur, CancellationToken ct)
    {
        if (file is null)
        {
            return;
        }

        var hasExistingPhotoError = ModelState.TryGetValue(nameof(ListingFormViewModel.Fotograf), out var entry) && entry.Errors.Count > 0;
        if (hasExistingPhotoError)
        {
            return;
        }

        var trimmedTur = tur?.Trim() ?? string.Empty;
        if (trimmedTur is not ("Kayip" or "Buluntu"))
        {
            ModelState.AddModelError(nameof(ListingFormViewModel.Fotograf), "Fotoğraf yalnızca kayıp ve buluntu ilanlarına eklenebilir.");
            return;
        }

        if (file.Length <= 0)
        {
            ModelState.AddModelError(nameof(ListingFormViewModel.Fotograf), "Seçilen fotoğraf dosyası boş olamaz.");
            return;
        }

        if (file.Length > ListingPhotoFiles.MaxBytes)
        {
            ModelState.AddModelError(nameof(ListingFormViewModel.Fotograf), "Fotoğraf boyutu en fazla 5 MB olabilir.");
            return;
        }

        await using var stream = file.OpenReadStream();
        var extension = await ListingPhotoFiles.ReadExtensionAsync(stream, file.FileName, file.ContentType, ct);
        if (extension is null)
        {
            ModelState.AddModelError(nameof(ListingFormViewModel.Fotograf), "Geçerli bir JPEG (.jpg/.jpeg), PNG (.png) veya WebP (.webp) fotoğrafı yükleyin.");
        }
    }

    private void LocalizeBindingErrors(ListingFormViewModel model)
    {
        // Binding errors on the split fields would otherwise only appear on hidden inputs.
        foreach (var (key, message) in new[]
        {
            (nameof(model.KategoriId), "Geçerli bir kategori seçin."),
            (nameof(model.BulusmaTarihiGun), "Geçerli bir buluşma tarihi seçin."),
            (nameof(model.BulusmaSaati), "Geçerli bir buluşma saati seçin."),
            (nameof(model.BulusmaZamani), "Geçerli bir buluşma tarihi ve saati seçin.")
        })
        {
            if (ModelState.TryGetValue(key, out var field) && field.Errors.Count > 0 && field.RawValue is not null &&
                (key != nameof(model.BulusmaZamani) || model.BulusmaZamani is null && !string.IsNullOrEmpty(field.AttemptedValue)))
            {
                field.Errors.Clear();
                ModelState.AddModelError(key, message);
            }
        }
    }

    private DateTimeOffset? ValidateAndConvertMeetingDate(ListingFormViewModel model)
    {
        var trimmedTur = model.Tur?.Trim() ?? string.Empty;
        var effectiveMeeting = model.GetEffectiveBulusmaZamani();
        model.BulusmaZamani = effectiveMeeting;
        if (effectiveMeeting.HasValue)
        {
            model.BulusmaTarihiGun ??= effectiveMeeting.Value.Date;
            model.BulusmaSaati ??= effectiveMeeting.Value.TimeOfDay;
        }

        var hasExistingError = ModelState.TryGetValue(nameof(model.BulusmaZamani), out var entry) && entry.Errors.Count > 0;

        if (trimmedTur == "Sosyal")
        {
            if (!model.BulusmaZamani.HasValue)
            {
                if (!hasExistingError)
                {
                    ModelState.AddModelError(nameof(model.BulusmaZamani), "Sosyal ilanlarda buluşma tarihi ve saati zorunludur.");
                }
                return null;
            }

            var localDate = DateTime.SpecifyKind(model.BulusmaZamani.Value, DateTimeKind.Local);
            var dto = new DateTimeOffset(localDate).ToUniversalTime();
            if (dto <= _clock.GetUtcNow())
            {
                if (!hasExistingError)
                {
                    ModelState.AddModelError(nameof(model.BulusmaZamani), "Buluşma tarihi gelecekte olmalıdır.");
                }
                return null;
            }

            return dto;
        }

        if (trimmedTur is "Kayip" or "Buluntu" && model.BulusmaZamani.HasValue && !hasExistingError)
        {
            ModelState.AddModelError(nameof(model.BulusmaZamani), "Kayıp ve buluntu ilanlarında buluşma tarihi boş olmalıdır.");
        }

        return null;
    }

    private async Task<IActionResult> FormErrorAsync(ListingFormViewModel model, CancellationToken ct,
        ListingOperationResult? result = null)
    {
        if (result?.IsNotFound == true) return NotFound();
        if (result?.IsForbidden == true) return Forbid();

        LocalizeBindingErrors(model);
        Response.StatusCode = result?.IsUnavailable == true || Response.StatusCode == StatusCodes.Status503ServiceUnavailable
            ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
        if (model.Fotograf is not null)
            ModelState.AddModelError(string.Empty, "Fotoğraf eklemek istiyorsanız dosyayı tekrar seçin.");
        model.Categories = await SafeGetCategoriesAsync(null, ct);
        return View(model);
    }

    private static bool IsLoadFailure(Exception ex, CancellationToken ct) =>
        ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException ||
        ex is OperationCanceledException && !ct.IsCancellationRequested;

    private async Task<IReadOnlyList<CategoryDto>> SafeGetCategoriesAsync(string? tur, CancellationToken ct)
    {
        try
        {
            return await listingService.GetCategoriesAsync(tur, ct);
        }
        catch (Exception ex) when (IsLoadFailure(ex, ct))
        {
            logger.LogError(ex, "Kategoriler yüklenirken veritabanı hatası oluştu.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return [];
        }
    }

    private Guid? GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private bool IsAdmin() => User.IsInRole(AppRoles.Administrator);
}
