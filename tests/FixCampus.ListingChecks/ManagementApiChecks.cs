using System.ComponentModel.DataAnnotations;
using System.Reflection;
using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers.Api;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

internal static class ManagementApiChecks
{
    public static void Run()
    {
        // 1. Yönetim API controller yetkilendirme ve önbellek koruması
        var moderationType = typeof(ModerationController);
        var moderationAuth = moderationType.GetCustomAttribute<AuthorizeAttribute>();
        Require(moderationAuth?.Policy == AppPolicies.AdministratorAccess,
            "ModerationController üzerinde AdministratorAccess politikası zorunludur.");
        Require(moderationType.GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true,
            "ModerationController NoStore taşımalıdır.");

        var categoriesType = typeof(CategoriesController);
        Require(categoriesType.GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true,
            "CategoriesController NoStore taşımalıdır.");
        foreach (var methodName in new[] { nameof(CategoriesController.Create), nameof(CategoriesController.Update), nameof(CategoriesController.Delete) })
        {
            var method = categoriesType.GetMethod(methodName);
            Require(method?.GetCustomAttribute<AuthorizeAttribute>()?.Policy == AppPolicies.AdministratorAccess,
                $"CategoriesController.{methodName} üzerinde AdministratorAccess politikası zorunludur.");
        }

        // 2. SaveCategoryRequest alan sınırları ve tür doğrulaması
        foreach (var (ad, tur, expectedValid) in new[]
        {
            ("Spor", "Sosyal", true),
            ("  Ab  ", "Kayip", true),
            (new string('k', 80), "Buluntu", true),
            ("", "Sosyal", false),
            ("   ", "Sosyal", false),
            ("A", "Sosyal", false),
            (" A ", "Kayip", false),
            (new string('k', 81), "Buluntu", false),
            ("Geçerli", "Root", false),
            ("Geçerli", "", false)
        })
        {
            var request = new SaveCategoryRequest { Ad = ad, Tur = tur };
            var isValid = Validator.TryValidateObject(request, new ValidationContext(request), new List<ValidationResult>(), true);
            Require(isValid == expectedValid, $"SaveCategoryRequest doğrulaması beklenmedik sonuç verdi: '{ad}' / '{tur}'.");
        }

        // 3. Türkçe büyük/küçük harf normalizasyonu ve geçerli tür normalizasyonu
        Require(CategoriesController.NormalizeCategoryName(" İletişim ") == "iletişim",
            "Kategori adı Türkçe İ/i normalizasyonunda hatalı.");
        Require(CategoriesController.NormalizeCategoryName("ISINMA") == "ısınma",
            "Kategori adı Türkçe I/ı normalizasyonunda hatalı.");
        Require(CategoriesController.NormalizeCategoryName("Spor") == CategoriesController.NormalizeCategoryName("spor"),
            "Aynı kategori adının farklı harf büyüklükleri eşitlenmelidir.");
        Require(CategoriesController.NormalizeListingType("sosyal") == "Sosyal" &&
            CategoriesController.NormalizeListingType(" KAYIP ") == "Kayip" &&
            CategoriesController.NormalizeListingType("buluntu") == "Buluntu" &&
            CategoriesController.NormalizeListingType("Root") is null &&
            CategoriesController.NormalizeListingType(" ") is null,
            "İlan/kategori tür normalizasyonu geçersiz değerleri reddetmelidir.");
        Require(ModerationController.NormalizeComplaintStatus("bekliyor") == "Bekliyor" &&
            ModerationController.NormalizeComplaintStatus(" INCELENDI ") == "Incelendi" &&
            ModerationController.NormalizeComplaintStatus("Gecersiz") is null &&
            ModerationController.NormalizeComplaintStatus(" ") is null,
            "Şikâyet durum normalizasyonu geçersiz değerleri reddetmelidir.");

        // 4. EF Core concurrency token, geçersiz tür 400 kontrolü ve PostgreSQL SQL çevirisi
        using var db = new FixCampusDbContext(new DbContextOptionsBuilder<FixCampusDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=unused;Username=test;Password=test").Options);

        // Geçersiz tür/durum sorgusu veritabanına gitmeden 400 BadRequest dönmelidir.
        Require(new CategoriesController(db).List("Root").GetAwaiter().GetResult() is BadRequestObjectResult,
            "GET /api/kategoriler geçersiz türde 400 dönmedi.");
        Require(new ModerationController(db).ListComplaints("Gecersiz").GetAwaiter().GetResult() is BadRequestObjectResult,
            "GET /api/yonetim/sikayetler geçersiz durum filtresinde 400 dönmedi.");
        var listings = new ListingsController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity(
                            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())],
                            "Supabase"))
                }
            }
        };
        Require(listings.List(tur: "Root").GetAwaiter().GetResult() is BadRequestObjectResult &&
            listings.PagedList(tur: "Root").GetAwaiter().GetResult() is BadRequestObjectResult &&
            listings.MyListings(tur: "Root").GetAwaiter().GetResult() is BadRequestObjectResult,
            "İlan listeleme uçları geçersiz türde 400 dönmedi.");
        var anonymousProfile = new ProfileController(db)
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }
        };
        Require(anonymousProfile.Get(default).GetAwaiter().GetResult() is UnauthorizedObjectResult &&
            anonymousProfile.Update(new UpdateProfileRequest { AdSoyad = "Test Kullanıcı" }, default).GetAwaiter().GetResult() is UnauthorizedObjectResult,
            "Eksik kullanıcı kimliğinde /api/profil 401 dönmedi.");

        var listingStatus = db.Model.FindEntityType(typeof(Ilan))?.FindProperty(nameof(Ilan.Durum));
        var complaintStatus = db.Model.FindEntityType(typeof(Sikayet))?.FindProperty(nameof(Sikayet.Durum));
        Require(listingStatus?.IsConcurrencyToken == true, "Ilan.Durum concurrency token olmalıdır.");
        Require(complaintStatus?.IsConcurrencyToken == true, "Sikayet.Durum concurrency token olmalıdır.");

        var normalized = CategoriesController.NormalizeCategoryName("İletişim");
        var duplicateSql = db.Kategoriler.AsNoTracking()
            .Where(x => x.Tur == "Sosyal" && x.Ad.Replace("İ", "i").Replace("I", "ı").ToLower() == normalized)
            .ToQueryString();
        Require(duplicateSql.Contains("\"Kategoriler\"") && duplicateSql.Contains("lower(") && duplicateSql.Contains("replace("),
            "Yinelenen kategori kontrolü PostgreSQL SQL'e doğru çevrilmelidir.");

        var complaintsSql = db.Sikayetler.AsNoTracking()
            .Where(x => x.Durum == "Bekliyor")
            .OrderBy(x => x.OlusturulmaTarihi)
            .Select(x => new AdminComplaintResponse(x.Id, x.IlanId, x.Ilan.Baslik,
                x.Ilan.Tur, x.Ilan.Durum, x.Ilan.Sahip.AdSoyad, x.Bildiren.AdSoyad,
                x.Neden, x.Durum, x.OlusturulmaTarihi))
            .ToQueryString();
        Require(complaintsSql.Contains("\"Sikayetler\"") && complaintsSql.Contains("\"Ilanlar\"") && complaintsSql.Contains("\"Profiller\""),
            "Yönetim şikâyet sorgusu PostgreSQL SQL'e doğru çevrilmelidir.");

        Console.WriteLine("PASS: Berna hafta 7 yönetim API politikaları, SaveCategoryRequest sınırları, Türkçe yinelenen ad normalizasyonu, concurrency token ve PostgreSQL SQL çevirisi.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
