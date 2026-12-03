using System.Data.Common;
using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FixCampus.Models;
using FixCampus.Web.Models;
using FixCampus.Web.Services;

namespace FixCampus.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;
    private readonly IListingService _listingService;

    public HomeController(ILogger<HomeController> logger, IListingService listingService)
    {
        _logger = logger;
        _listingService = listingService;
    }

    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        ViewData["Title"] = "Ana Sayfa";
        var currentUserId = GetCurrentUserId();

        try
        {
            var paged = await _listingService.GetListingsAsync(null, null, null, 1, 50, currentUserId, ct);
            var items = paged.Items;

            var vm = new HomeFeedViewModel
            {
                Listings = items,
                TotalCount = paged.TotalCount,
                SocialCount = items.Count(x => x.Tur == "Sosyal"),
                LostCount = items.Count(x => x.Tur == "Kayip"),
                FoundCount = items.Count(x => x.Tur == "Buluntu"),
                SolvedCount = items.Count(x => x.Durum == "Cozuldu")
            };

            return View(vm);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            _logger.LogError(ex, "Ana sayfa ilan akışı yüklenirken veritabanı hatası oluştu.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(new HomeFeedViewModel
            {
                ErrorMessage = "İlan akışı yüklenemedi. Bağlantınızı kontrol edip tekrar deneyin."
            });
        }
    }

    private Guid? GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public IActionResult Radar()
    {
        ViewData["Title"] = "Sosyal Radar - Buluşmalar";
        return View();
    }

    public IActionResult LostFound()
    {
        ViewData["Title"] = "Kayıp & Buluntu İlanları";
        return View();
    }

    public IActionResult Ads()
    {
        ViewData["Title"] = "Tüm İlanlar";
        return View();
    }

    public IActionResult Plan()
    {
        ViewData["Title"] = "Proje Planı ve Görev Dağılımı";
        return View();
    }

    public IActionResult Privacy()
    {
        ViewData["Title"] = "Gizlilik İlkeleri";
        return View();
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
