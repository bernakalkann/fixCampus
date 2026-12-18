using System.Reflection;
using FixCampus.Controllers;
using FixCampus.Web.Authorization;
using FixCampus.Web.Controllers;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

internal static class FinalWebChecks
{
    public static void Run()
    {
        var webRoot = FindWebProjectRoot();
        string ReadWebFile(params string[] segments) =>
            File.ReadAllText(Path.Combine([webRoot, .. segments]));

        // 1. Tüm korumalı MVC controller yetki politikaları
        Require(typeof(HomeController).GetCustomAttribute<AuthorizeAttribute>() is not null,
            "HomeController [Authorize] taşımalıdır.");
        Require(typeof(IlanlarController).GetCustomAttribute<AuthorizeAttribute>() is not null,
            "IlanlarController [Authorize] taşımalıdır.");
        Require(typeof(IlanBildirimleriController).GetCustomAttribute<AuthorizeAttribute>() is not null,
            "IlanBildirimleriController [Authorize] taşımalıdır.");
        var adminAuth = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>();
        Require(adminAuth is not null && adminAuth.Roles == AppRoles.Administrator,
            "AdminController yalnızca Yonetici rolüne açık olmalıdır.");

        // 2. Eski 1. hafta statik Home aksiyonları canlı Ilanlar akışına yönlendirmeli
        var home = new HomeController(NullLogger<HomeController>.Instance, null!);
        var radarRedirect = home.Radar() as RedirectToActionResult;
        Require(radarRedirect is { ControllerName: "Ilanlar", ActionName: "Index" }
            && Equals(radarRedirect.RouteValues?["tur"], "Sosyal"),
            "Home/Radar canlı /Ilanlar?tur=Sosyal akışına yönlendirmelidir.");

        var lostFoundRedirect = home.LostFound() as RedirectToActionResult;
        Require(lostFoundRedirect is { ControllerName: "Ilanlar", ActionName: "Index" }
            && Equals(lostFoundRedirect.RouteValues?["kayipBuluntu"], true),
            "Home/LostFound canlı /Ilanlar?kayipBuluntu=true akışına yönlendirmelidir.");

        var adsRedirect = home.Ads() as RedirectToActionResult;
        Require(adsRedirect is { ControllerName: "Ilanlar", ActionName: "Index" },
            "Home/Ads canlı /Ilanlar akışına yönlendirmelidir.");

        foreach (var legacyView in new[] { "Radar.cshtml", "LostFound.cshtml", "Ads.cshtml" })
        {
            Require(!File.Exists(Path.Combine(webRoot, "Views", "Home", legacyView)),
                $"Kullanılmayan eski 1. hafta statik görünümü kaldırılmış olmalıdır: Views/Home/{legacyView}");
        }

        var planView = ReadWebFile("Views", "Home", "Plan.cshtml");
        Require(!planView.Contains("Mevcut Çalışma", StringComparison.Ordinal),
            "Home/Plan.cshtml ekip tablosunda eski 'Mevcut Çalışma' rozeti kalmamalıdır.");

        // 3. Profil ekranı canlı istatistik sorguları ve statik metin temizliği
        var accountController = ReadWebFile("Controllers", "AccountController.cs");
        Require(accountController.Contains("model.ActiveListingsCount = await _db.Ilanlar", StringComparison.Ordinal)
            && accountController.Contains("model.JoinedMeetupsCount = await _db.Katilimlar", StringComparison.Ordinal)
            && accountController.Contains("model.SolvedLostFoundCount = await _db.Ilanlar", StringComparison.Ordinal),
            "AccountController.PopulateProfileAsync profil istatistiklerini canlı veritabanından hesaplamalıdır.");

        var profileView = ReadWebFile("Views", "Account", "Profile.cshtml");
        Require(!profileView.Contains("Ekim 2026", StringComparison.Ordinal)
            && profileView.Contains("Supabase Auth ile korunmaktadır", StringComparison.Ordinal),
            "Account/Profile.cshtml statik 'Ekim 2026' yer tutucu metnini içermemelidir.");

        // 4. Detay ekranında fotoğraf silme onayı ve İlanı Bildir bağlantısı
        var detayView = ReadWebFile("Views", "Ilanlar", "Detay.cshtml");
        Require(detayView.Contains("asp-action=\"FotografSil\"", StringComparison.Ordinal)
            && detayView.Contains("İlan fotoğrafı kalıcı olarak kaldırılsın mı?", StringComparison.Ordinal),
            "Ilanlar/Detay.cshtml fotoğraf silme işleminde onay istemelidir.");
        Require(detayView.Contains("asp-controller=\"IlanBildirimleri\"", StringComparison.Ordinal)
            && detayView.Contains("asp-action=\"Bildir\"", StringComparison.Ordinal),
            "Ilanlar/Detay.cshtml sahip olmayan kullanıcılar için İlanı Bildir bağlantısını sunmalıdır.");

        // 5. Giriş/Kayıt/Şifre Sıfırlama ekranları son cila ve aktif görünümlerde kırık href="#" kontrolü
        var loginView = ReadWebFile("Views", "Account", "Login.cshtml");
        Require(loginView.Contains("getElementById('inputIcon')", StringComparison.Ordinal)
            && loginView.Contains("flex-wrap gap-1", StringComparison.Ordinal),
            "Account/Login.cshtml sekme geçişinde giriş simgesini güncellemeli ve sekmeleri sarmalamalıdır.");

        string[][] activeViews =
        [
            ["Views", "Shared", "_Layout.cshtml"],
            ["Views", "Home", "Index.cshtml"],
            ["Views", "Home", "Plan.cshtml"],
            ["Views", "Ilanlar", "Index.cshtml"],
            ["Views", "Ilanlar", "Detay.cshtml"],
            ["Views", "Ilanlar", "Yeni.cshtml"],
            ["Views", "Ilanlar", "Duzenle.cshtml"],
            ["Views", "Ilanlar", "Benim.cshtml"],
            ["Views", "IlanBildirimleri", "Bildir.cshtml"],
            ["Views", "Admin", "Index.cshtml"],
            ["Views", "Account", "Login.cshtml"],
            ["Views", "Account", "Register.cshtml"],
            ["Views", "Account", "Profile.cshtml"],
            ["Views", "Account", "ForgotPassword.cshtml"],
            ["Views", "Account", "AccessDenied.cshtml"]
        ];
        foreach (var path in activeViews)
        {
            var content = ReadWebFile(path);
            Require(!content.Contains("href=\"#\"", StringComparison.Ordinal),
                $"Aktif görünümde kırık/yer tutucu href=\"#\" bağlantısı bulunmamalıdır: {string.Join('/', path)}");
        }

        Console.WriteLine("PASS: Tüm Hafta 9 final web kontrolleri (Yetki politikaları, canlı profil sayaçları, eski rota yönlendirmeleri, fotoğraf silme onayı, giriş sekme cilası ve sıfır kırık bağlantı) başarıyla doğrulandı.");
    }

    private static string FindWebProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "FixCampus.Web");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("src/FixCampus.Web proje dizini bulunamadı.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
