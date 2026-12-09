using System.Reflection;
using FixCampus.Web.Authorization;
using FixCampus.Web.Controllers;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

internal static class AdminPanelChecks
{
    public static async Task RunAsync()
    {
        // 1. AdminController yetkilendirme, önbellek ve CSRF nitelikleri
        var controllerType = typeof(AdminController);
        var authorizeAttr = controllerType.GetCustomAttribute<AuthorizeAttribute>();
        Require(
            authorizeAttr is not null && authorizeAttr.Roles == AppRoles.Administrator,
            "AdminController üzerinde [Authorize(Roles = \"Yonetici\")] zorunludur.");

        var responseCacheAttr = controllerType.GetCustomAttribute<ResponseCacheAttribute>();
        Require(
            responseCacheAttr is not null && responseCacheAttr.NoStore,
            "AdminController önbelleksiz (NoStore = true) olmalıdır.");

        var declaredMethods = controllerType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Require(
            !declaredMethods.Any(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null),
            "AdminController içinde [AllowAnonymous] aksiyon bulunmamalıdır.");

        var postMethods = declaredMethods
            .Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null)
            .ToList();
        Require(postMethods.Count >= 5, "AdminController üzerinde beklenen POST yönetim aksiyonları eksik.");
        Require(
            postMethods.All(m => m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() is not null),
            "AdminController içindeki tüm POST aksiyonları [ValidateAntiForgeryToken] taşımalıdır.");

        // 2. Gerçek AdminPanelService girdi doğrulamaları + PostgreSQL EF Core sorgu çevirisi
        await using (var npgsqlDb = new FixCampusDbContext(new DbContextOptionsBuilder<FixCampusDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=unused;Username=test;Password=test").Options))
        {
            var realService = new AdminPanelService(npgsqlDb, NullLogger<AdminPanelService>.Instance);

            var shortName = await realService.AddCategoryAsync("A", "Sosyal");
            Require(!shortName.Success && shortName.Message!.Contains("2–80"),
                "2 karakterden kısa kategori adı reddedilmelidir.");

            var longName = await realService.AddCategoryAsync(new string('x', 81), "Sosyal");
            Require(!longName.Success && longName.Message!.Contains("2–80"),
                "80 karakterden uzun kategori adı reddedilmelidir.");

            var invalidType = await realService.AddCategoryAsync("Geçerli Ad", "GecersizTur");
            Require(!invalidType.Success && invalidType.Message!.Contains("Sosyal, Kayip veya Buluntu"),
                "Geçersiz kategori türü reddedilmelidir.");

            var emptyUpdate = await realService.UpdateCategoryAsync(Guid.Empty, "Test", "Sosyal");
            Require(!emptyUpdate.Success, "Boş kategori kimliği güncellemede reddedilmelidir.");

            var emptyDelete = await realService.DeleteCategoryAsync(Guid.Empty);
            Require(!emptyDelete.Success, "Boş kategori kimliği silmede reddedilmelidir.");

            var emptyComplaint = await realService.ReviewComplaintAsync(Guid.Empty, true);
            Require(!emptyComplaint.Success, "Boş şikâyet kimliği incelemede reddedilmelidir.");

            var complaintsSql = npgsqlDb.Sikayetler.AsNoTracking()
                .Where(x => x.Durum == "Bekliyor")
                .OrderBy(x => x.OlusturulmaTarihi)
                .Select(x => new AdminComplaintItemViewModel(
                    x.Id, x.IlanId, x.Ilan.Baslik, x.Ilan.Tur, x.Ilan.Durum,
                    x.Ilan.Sahip.AdSoyad, x.Bildiren.AdSoyad, x.Neden, x.Durum, x.OlusturulmaTarihi))
                .ToQueryString();
            Require(complaintsSql.Contains("\"Sikayetler\"") && complaintsSql.Contains("\"Ilanlar\"") && complaintsSql.Contains("\"Profiller\""),
                "Şikâyet inceleme sorgusu PostgreSQL SQL'e doğru çevrilmelidir.");

            var categoriesSql = npgsqlDb.Kategoriler.AsNoTracking()
                .OrderBy(x => x.Tur).ThenBy(x => x.Ad)
                .Select(x => new AdminCategoryItemViewModel(x.Id, x.Ad, x.Tur, x.Ilanlar.Count()))
                .ToQueryString();
            Require(categoriesSql.Contains("\"Kategoriler\"") && categoriesSql.Contains("\"Ilanlar\""),
                "Kategori ilan sayısı sorgusu PostgreSQL SQL'e doğru çevrilmelidir.");
        }

        // 3. AdminController tam panel akışları (Kategori CRUD/Kilit, Şikâyet İnceleme, Gizleme ve Filtre Koruma)
        var fakeService = new InMemoryAdminPanelService();
        var controller = CreateController(fakeService);

        // 3A. Başlangıç görünümü ve sayaçlar
        var indexResult = await controller.Index("Bekliyor", null);
        Require(indexResult is ViewResult { Model: AdminPanelViewModel dash }
            && dash.PendingComplaintsCount == 2
            && dash.HiddenListingsCount == 0
            && dash.TotalCategoriesCount == 3
            && dash.Complaints.Count == 2,
            "Admin Index başlangıç verileri beklenen değerlerde değil.");

        // 3B. Kategori ekleme, yinelenen ad engeli, ilanlı tür kilidi ve silme kuralları
        var dupAddRes = await controller.AddCategory("kahve buluşması", "Sosyal", "Bekliyor", "Sosyal");
        Require(dupAddRes is RedirectToActionResult { ActionName: nameof(AdminController.Index) } r1
            && Equals(r1.RouteValues?["kategoriTur"], "Sosyal")
            && controller.TempData["ErrorMessage"] is string err1 && err1.Contains("zaten var"),
            "Yinelenen kategori adı hata mesajıyla reddedilmelidir.");

        var okAddRes = await controller.AddCategory("Kulüp Etkinliği", "Sosyal", "Bekliyor", null);
        Require(okAddRes is RedirectToActionResult && controller.TempData["SuccessMessage"] is string,
            "Yeni kategori başarıyla eklenmelidir.");

        var blockedTypeChange = await controller.EditCategory(fakeService.UsedCategoryId, "Elektronik", "Buluntu", "Bekliyor", null);
        Require(blockedTypeChange is RedirectToActionResult
            && controller.TempData["ErrorMessage"] is string err2 && err2.Contains("türü değiştirilemez"),
            "İlanı bulunan kategorinin türü değiştirilememelidir.");

        var okRename = await controller.EditCategory(fakeService.UsedCategoryId, "Elektronik & Aksesuar", "Kayip", "Bekliyor", null);
        Require(okRename is RedirectToActionResult && controller.TempData["SuccessMessage"] is string,
            "İlanı bulunan kategorinin adı aynı türde güncellenebilmelidir.");

        var blockedDelete = await controller.DeleteCategory(fakeService.UsedCategoryId, "Bekliyor", null);
        Require(blockedDelete is RedirectToActionResult
            && controller.TempData["ErrorMessage"] is string err3 && err3.Contains("silinemez"),
            "İlanı bulunan kategori silinememelidir.");

        var okDelete = await controller.DeleteCategory(fakeService.UnusedCategoryId, "Bekliyor", null);
        Require(okDelete is RedirectToActionResult && controller.TempData["SuccessMessage"] is string,
            "Kullanılmayan kategori silinebilmelidir.");

        // 3C. Şikâyet inceleme: İlanı Koru & İlanı Gizle + ortak akıştan gizlenme kuralı
        var approveRes = await controller.ApproveListing(fakeService.KeepComplaintId, "Bekliyor", null);
        Require(approveRes is RedirectToActionResult && controller.TempData["SuccessMessage"] is string
            && fakeService.GetListingStatus(fakeService.KeepListingId) == "Aktif",
            "İlanı koru işlemi ilanı aktif bırakıp bildirimi kapatmalıdır.");

        var repeatRes = await controller.HideListing(fakeService.KeepComplaintId, "Bekliyor", null);
        Require(repeatRes is RedirectToActionResult
            && controller.TempData["ErrorMessage"] is string err4 && err4.Contains("daha önce incelenmiş"),
            "Kapatılmış şikâyet tekrar işlenememelidir.");

        var hideRes = await controller.HideListing(fakeService.HideComplaintId, "Bekliyor", null);
        Require(hideRes is RedirectToActionResult && controller.TempData["SuccessMessage"] is string
            && fakeService.GetListingStatus(fakeService.HideListingId) == "Gizli",
            "İlanı gizle işlemi ilanı 'Gizli' yapıp bildirimi kapatmalıdır.");

        // Gizlenen ilanın ortak ListingQueries akışından düştüğünü doğrula
        var visibleQueryResult = ListingQueries.Filter(fakeService.BuildListingsQueryable(), false, null, null, null).ToList();
        Require(visibleQueryResult.All(x => x.Id != fakeService.HideListingId)
            && visibleQueryResult.Any(x => x.Id == fakeService.KeepListingId),
            "Gizlenen ilan ortak ilan akışında görünmemelidir.");

        // İnceleme sonrası dashboard sayaçları
        var afterView = (ViewResult)await controller.Index("Incelendi", "Sosyal");
        var afterVm = (AdminPanelViewModel)afterView.Model!;
        Require(afterVm.PendingComplaintsCount == 0
            && afterVm.ReviewedComplaintsCount == 2
            && afterVm.HiddenListingsCount == 1
            && afterVm.Complaints.Count == 2
            && afterVm.Categories.All(c => c.Tur == "Sosyal"),
            "İnceleme sonrası panel sayaçları ve filtreleri güncel olmalıdır.");

        // 4. Veritabanı kesintisinde 503 kontrollü hata yönetimi
        var failingController = CreateController(new FailingAdminPanelService());
        var errorView = await failingController.Index("Bekliyor", null);
        Require(errorView is ViewResult { Model: AdminPanelViewModel { ErrorMessage: not null } }
            && failingController.Response.StatusCode == StatusCodes.Status503ServiceUnavailable,
            "Veritabanı kesintisinde AdminController 503 ve kontrollü hata mesajı dönmelidir.");

        Console.WriteLine("PASS: Tüm Hafta 7 yönetici paneli kontrolleri (Yetki, CSRF, PostgreSQL SQL çevirisi, Kategori CRUD/Kilit, Şikâyet İnceleme, İlan Gizleme ve 503 Hata Yönetimi) başarıyla doğrulandı.");
    }

    private static AdminController CreateController(IAdminPanelService service)
    {
        var httpContext = new DefaultHttpContext();
        return new AdminController(service, NullLogger<AdminController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new AdminTempDataProvider())
        };
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class InMemoryAdminPanelService : IAdminPanelService
    {
        public Guid SocialCategoryId { get; } = Guid.NewGuid();
        public Guid UsedCategoryId { get; } = Guid.NewGuid();
        public Guid UnusedCategoryId { get; } = Guid.NewGuid();
        public Guid HideListingId { get; } = Guid.NewGuid();
        public Guid KeepListingId { get; } = Guid.NewGuid();
        public Guid HideComplaintId { get; } = Guid.NewGuid();
        public Guid KeepComplaintId { get; } = Guid.NewGuid();

        private readonly List<(Guid Id, string Ad, string Tur)> _categories;
        private readonly List<(Guid Id, Guid CategoryId, string Tur, string Baslik, string Durum, DateTimeOffset? BulusmaTarihi)> _listings;
        private readonly List<(Guid Id, Guid IlanId, string Neden, string Durum, DateTimeOffset Tarih)> _complaints;

        public InMemoryAdminPanelService()
        {
            _categories =
            [
                (SocialCategoryId, "Kahve Buluşması", "Sosyal"),
                (UsedCategoryId, "Elektronik", "Kayip"),
                (UnusedCategoryId, "Kullanılmayan", "Buluntu")
            ];
            _listings =
            [
                (HideListingId, UsedCategoryId, "Kayip", "Uygunsuz Satılık İlan", "Aktif", null),
                (KeepListingId, SocialCategoryId, "Sosyal", "Kütüphane Çalışma Grubu", "Aktif", DateTimeOffset.UtcNow.AddDays(2))
            ];
            _complaints =
            [
                (HideComplaintId, HideListingId, "Ticari satış yapılıyor.", "Bekliyor", DateTimeOffset.UtcNow.AddMinutes(-30)),
                (KeepComplaintId, KeepListingId, "Yanlışlıkla bildirildi.", "Bekliyor", DateTimeOffset.UtcNow.AddMinutes(-10))
            ];
        }

        public string GetListingStatus(Guid id) => _listings.Single(x => x.Id == id).Durum;

        public IQueryable<Ilan> BuildListingsQueryable() => _listings.Select(x => new Ilan
        {
            Id = x.Id,
            KategoriId = x.CategoryId,
            Tur = x.Tur,
            Baslik = x.Baslik,
            Aciklama = "Test",
            Yer = "Kampüs",
            Durum = x.Durum,
            BulusmaTarihi = x.BulusmaTarihi
        }).AsQueryable();

        public Task<AdminPanelViewModel> GetDashboardAsync(string? complaintStatus = "Bekliyor", string? categoryTur = null, CancellationToken ct = default)
        {
            var status = complaintStatus is "Incelendi" or "Tumu" ? complaintStatus : "Bekliyor";
            var filteredComplaints = _complaints
                .Where(c => status == "Tumu" || c.Durum == status)
                .Select(c =>
                {
                    var l = _listings.Single(x => x.Id == c.IlanId);
                    return new AdminComplaintItemViewModel(c.Id, c.IlanId, l.Baslik, l.Tur, l.Durum, "Sahip", "Bildiren", c.Neden, c.Durum, c.Tarih);
                })
                .ToList();

            var filteredCategories = _categories
                .Where(c => string.IsNullOrEmpty(categoryTur) || c.Tur == categoryTur)
                .Select(c => new AdminCategoryItemViewModel(c.Id, c.Ad, c.Tur, _listings.Count(l => l.CategoryId == c.Id)))
                .ToList();

            return Task.FromResult(new AdminPanelViewModel
            {
                TotalVisibleListings = _listings.Count(x => x.Durum != "Gizli"),
                ActiveSocialCount = _listings.Count(x => x.Tur == "Sosyal" && x.Durum == "Aktif"),
                LostFoundCount = _listings.Count(x => x.Tur is "Kayip" or "Buluntu" && x.Durum != "Gizli"),
                HiddenListingsCount = _listings.Count(x => x.Durum == "Gizli"),
                PendingComplaintsCount = _complaints.Count(x => x.Durum == "Bekliyor"),
                ReviewedComplaintsCount = _complaints.Count(x => x.Durum == "Incelendi"),
                TotalCategoriesCount = _categories.Count,
                SelectedComplaintStatus = status,
                SelectedCategoryTur = categoryTur,
                Complaints = filteredComplaints,
                Categories = filteredCategories
            });
        }

        public Task<AdminOperationResult> ReviewComplaintAsync(Guid complaintId, bool hideListing, CancellationToken ct = default)
        {
            var idx = _complaints.FindIndex(x => x.Id == complaintId);
            if (idx < 0) return Task.FromResult(new AdminOperationResult(false, "Şikâyet bulunamadı.", IsNotFound: true));
            if (_complaints[idx].Durum != "Bekliyor")
                return Task.FromResult(new AdminOperationResult(false, "Bu şikâyet daha önce incelenmiş.", IsConflict: true));

            var c = _complaints[idx];
            _complaints[idx] = c with { Durum = "Incelendi" };
            if (hideListing)
            {
                var lIdx = _listings.FindIndex(x => x.Id == c.IlanId);
                _listings[lIdx] = _listings[lIdx] with { Durum = "Gizli" };
            }
            return Task.FromResult(new AdminOperationResult(true, hideListing ? "Gizlendi." : "Korundu."));
        }

        public Task<AdminOperationResult> AddCategoryAsync(string ad, string tur, CancellationToken ct = default)
        {
            var trimmed = ad.Trim();
            if (_categories.Any(c => c.Tur == tur && string.Equals(c.Ad, trimmed, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true));
            _categories.Add((Guid.NewGuid(), trimmed, tur));
            return Task.FromResult(new AdminOperationResult(true, "Eklendi."));
        }

        public Task<AdminOperationResult> UpdateCategoryAsync(Guid id, string ad, string tur, CancellationToken ct = default)
        {
            var idx = _categories.FindIndex(c => c.Id == id);
            if (idx < 0) return Task.FromResult(new AdminOperationResult(false, "Kategori bulunamadı.", IsNotFound: true));
            if (_categories[idx].Tur != tur && _listings.Any(l => l.CategoryId == id))
                return Task.FromResult(new AdminOperationResult(false, "İlanı bulunan kategorinin türü değiştirilemez.", IsConflict: true));
            var trimmed = ad.Trim();
            if (_categories.Any(c => c.Id != id && c.Tur == tur && string.Equals(c.Ad, trimmed, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(new AdminOperationResult(false, "Bu türde aynı adlı bir kategori zaten var.", IsConflict: true));
            _categories[idx] = (id, trimmed, tur);
            return Task.FromResult(new AdminOperationResult(true, "Güncellendi."));
        }

        public Task<AdminOperationResult> DeleteCategoryAsync(Guid id, CancellationToken ct = default)
        {
            var idx = _categories.FindIndex(c => c.Id == id);
            if (idx < 0) return Task.FromResult(new AdminOperationResult(false, "Kategori bulunamadı.", IsNotFound: true));
            if (_listings.Any(l => l.CategoryId == id))
                return Task.FromResult(new AdminOperationResult(false, "İlanı bulunan kategori silinemez.", IsConflict: true));
            _categories.RemoveAt(idx);
            return Task.FromResult(new AdminOperationResult(true, "Silindi."));
        }
    }

    private sealed class FailingAdminPanelService : IAdminPanelService
    {
        public Task<AdminPanelViewModel> GetDashboardAsync(string? complaintStatus = "Bekliyor", string? categoryTur = null, CancellationToken ct = default)
            => throw new TimeoutException("Simüle edilmiş veritabanı zaman aşımı.");
        public Task<AdminOperationResult> ReviewComplaintAsync(Guid complaintId, bool hideListing, CancellationToken ct = default)
            => Task.FromResult(new AdminOperationResult(false, "Hata"));
        public Task<AdminOperationResult> AddCategoryAsync(string ad, string tur, CancellationToken ct = default)
            => Task.FromResult(new AdminOperationResult(false, "Hata"));
        public Task<AdminOperationResult> UpdateCategoryAsync(Guid id, string ad, string tur, CancellationToken ct = default)
            => Task.FromResult(new AdminOperationResult(false, "Hata"));
        public Task<AdminOperationResult> DeleteCategoryAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(new AdminOperationResult(false, "Hata"));
    }

    private sealed class AdminTempDataProvider : ITempDataProvider
    {
        private IDictionary<string, object?> _data = new Dictionary<string, object?>();
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>(_data);
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) => _data = new Dictionary<string, object?>(values);
    }
}
