using System.Data.Common;
using FixCampus.Web.Authorization;
using FixCampus.Web.Models;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers;

[Authorize(Roles = AppRoles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminController(
    IAdminPanelService adminPanelService,
    ILogger<AdminController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        try
        {
            var vm = await adminPanelService.GetDashboardAsync(durum, kategoriTur, ct);
            return View(vm);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Yönetici paneli verileri yüklenirken veritabanı hatası oluştu.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(new AdminPanelViewModel
            {
                SelectedComplaintStatus = string.IsNullOrWhiteSpace(durum) ? "Bekliyor" : durum,
                SelectedCategoryTur = kategoriTur,
                ErrorMessage = "Yönetici paneli verileri yüklenemedi. Veritabanı bağlantınızı kontrol edip tekrar deneyin."
            });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> HideListing(
        Guid complaintId,
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        var result = await adminPanelService.ReviewComplaintAsync(complaintId, hideListing: true, ct);
        ApplyResultTempData(result, "İlan gizlendi ve bildirim kapatıldı.", "Şikâyet işlemi tamamlanamadı.");
        return RedirectToAction(nameof(Index), new { durum, kategoriTur });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveListing(
        Guid complaintId,
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        var result = await adminPanelService.ReviewComplaintAsync(complaintId, hideListing: false, ct);
        ApplyResultTempData(result, "Bildirim incelendi olarak kapatıldı.", "Şikâyet işlemi tamamlanamadı.");
        return RedirectToAction(nameof(Index), new { durum, kategoriTur });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddCategory(
        string ad,
        string tur,
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        var result = await adminPanelService.AddCategoryAsync(ad, tur, ct);
        ApplyResultTempData(result, "Kategori eklendi.", "Kategori eklenemedi.");
        return RedirectToAction(nameof(Index), new { durum, kategoriTur });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(
        Guid id,
        string ad,
        string tur,
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        var result = await adminPanelService.UpdateCategoryAsync(id, ad, tur, ct);
        ApplyResultTempData(result, "Kategori güncellendi.", "Kategori güncellenemedi.");
        return RedirectToAction(nameof(Index), new { durum, kategoriTur });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCategory(
        Guid id,
        string? durum = "Bekliyor",
        string? kategoriTur = null,
        CancellationToken ct = default)
    {
        var result = await adminPanelService.DeleteCategoryAsync(id, ct);
        ApplyResultTempData(result, "Kategori silindi.", "Kategori silinemedi.");
        return RedirectToAction(nameof(Index), new { durum, kategoriTur });
    }

    private void ApplyResultTempData(AdminOperationResult result, string defaultSuccess, string defaultError)
    {
        if (result.Success)
        {
            TempData["SuccessMessage"] = result.Message ?? defaultSuccess;
        }
        else
        {
            TempData["ErrorMessage"] = result.Message ?? defaultError;
        }
    }
}
