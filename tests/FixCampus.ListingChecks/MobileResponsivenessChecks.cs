internal static class MobileResponsivenessChecks
{
    public static void Run()
    {
        var webRoot = FindWebProjectRoot();
        string ReadWebFile(params string[] segments) =>
            File.ReadAllText(Path.Combine([webRoot, .. segments]));

        // 1. responsive.css varlığı ve temel mobil kırılım / taşma kuralları
        var responsiveCss = ReadWebFile("wwwroot", "css", "responsive.css");
        Require(responsiveCss.Contains("overflow-x: clip", StringComparison.Ordinal),
            "responsive.css yatay taşma koruması (overflow-x: clip) içermelidir.");
        Require(responsiveCss.Contains(".text-truncate-2", StringComparison.Ordinal)
            && responsiveCss.Contains(".text-truncate-3", StringComparison.Ordinal),
            "responsive.css çok satırlı kart metin kırpma sınıflarını (.text-truncate-2/.text-truncate-3) tanımlamalıdır.");
        Require(responsiveCss.Contains("@media (max-width: 991.98px)", StringComparison.Ordinal)
            && responsiveCss.Contains("@media (max-width: 767.98px)", StringComparison.Ordinal)
            && responsiveCss.Contains("@media (max-width: 575.98px)", StringComparison.Ordinal)
            && responsiveCss.Contains("@media (min-width: 576px)", StringComparison.Ordinal),
            "responsive.css <992px, <768px, <576px ve >=576px kırılımlarını içermelidir.");
        Require(responsiveCss.Contains("font-size: 16px", StringComparison.Ordinal),
            "responsive.css mobil form alanlarında iOS otomatik yakınlaştırmasını önleyen 16px kuralını içermelidir.");
        Require(responsiveCss.Contains("flex: 1 0 100%", StringComparison.Ordinal),
            "responsive.css mobil profil menüsünün tam satır kaplamasını (flex: 1 0 100%) sağlamalıdır.");

        // .fc-stat-grid 2x2 kenarlık temizliğinin 767.98px kırılımında olduğunu doğrula (576px-767px kapsamı)
        var mdBlockIndex = responsiveCss.IndexOf("@media (max-width: 767.98px)", StringComparison.Ordinal);
        var smBlockIndex = responsiveCss.IndexOf("@media (max-width: 575.98px)", StringComparison.Ordinal);
        var statGridIndex = responsiveCss.IndexOf(".fc-stat-grid > .col-6:nth-child(odd)", StringComparison.Ordinal);
        Require(mdBlockIndex >= 0 && statGridIndex > mdBlockIndex && statGridIndex < smBlockIndex,
            ".fc-stat-grid kenarlık kuralları 576px-767px aralığını da kapsayacak şekilde @media (max-width: 767.98px) içinde olmalıdır.");
        Require(responsiveCss.Contains(".fc-icon-touch-btn", StringComparison.Ordinal)
            && responsiveCss.Contains("min-height: 40px", StringComparison.Ordinal),
            "responsive.css mobil ikon butonları için en az 40px dokunmatik hedef tanımlamalıdır.");

        // 2. _Layout.cshtml viewport, responsive.css, esnek arama, erişilebilir profil menüsü ve çift Admin uyarısı önlemi
        var layout = ReadWebFile("Views", "Shared", "_Layout.cshtml");
        Require(layout.Contains("name=\"viewport\"", StringComparison.Ordinal)
            && layout.Contains("width=device-width, initial-scale=1.0", StringComparison.Ordinal),
            "_Layout.cshtml doğru mobil viewport meta etiketi içermelidir.");
        Require(layout.Contains("~/css/responsive.css", StringComparison.Ordinal),
            "_Layout.cshtml responsive.css dosyasını yüklemelidir.");
        Require(layout.Contains("fc-nav-select", StringComparison.Ordinal)
            && layout.Contains("fc-nav-input", StringComparison.Ordinal)
            && layout.Contains("fc-nav-actions", StringComparison.Ordinal),
            "_Layout.cshtml mobil uyumlu navbar arama ve aksiyon sınıflarını kullanmalıdır.");
        Require(layout.Contains("aria-label=\"Hesap menüsü", StringComparison.Ordinal)
            && !layout.Contains("d-none d-sm-inline\">@User.Identity.Name", StringComparison.Ordinal),
            "_Layout.cshtml profil menüsü butonunda aria-label ve görünür kullanıcı adı sunmalıdır.");
        Require(layout.Contains("not (\"Account\" or \"Admin\")", StringComparison.Ordinal),
            "_Layout.cshtml Admin ekranında çift TempData uyarısı göstermemelidir.");

        // 3. Home/Index.cshtml taşmayan sarmalayan akış filtreleri ve masaüstü fotoğraf kartı genişliği
        var homeIndex = ReadWebFile("Views", "Home", "Index.cshtml");
        Require(homeIndex.Contains("fc-filter-pills", StringComparison.Ordinal)
            && !homeIndex.Contains("btn-group btn-group-sm", StringComparison.Ordinal),
            "Home/Index.cshtml dar ekranda taşan btn-group yerine sarmalayan fc-filter-pills kullanmalıdır.");
        Require(homeIndex.Contains("fc-feed-thumb", StringComparison.Ordinal)
            && homeIndex.Contains("fc-feed-thumb-link", StringComparison.Ordinal)
            && !homeIndex.Contains("w-100 w-sm-auto", StringComparison.Ordinal)
            && homeIndex.Contains("text-truncate-3", StringComparison.Ordinal),
            "Home/Index.cshtml masaüstünde taşma yapan w-100 w-sm-auto yerine fc-feed-thumb-link ve mobil kırpma sınıflarını kullanmalıdır.");

        // 3B. Yeni.cshtml ve Duzenle.cshtml mobil tam genişlik form buton satırı
        var yeni = ReadWebFile("Views", "Ilanlar", "Yeni.cshtml");
        var duzenle = ReadWebFile("Views", "Ilanlar", "Duzenle.cshtml");
        Require(yeni.Contains("fc-form-actions", StringComparison.Ordinal)
            && duzenle.Contains("fc-form-actions", StringComparison.Ordinal),
            "Yeni.cshtml ve Duzenle.cshtml alt form butonlarında fc-form-actions sınıfını kullanmalıdır.");

        // 4. Benim.cshtml ve Admin/Index.cshtml mobil kart listeleri + geçerli Bootstrap 5 sınıfları + 40px hedefler
        var benim = ReadWebFile("Views", "Ilanlar", "Benim.cshtml");
        Require(benim.Contains("d-md-none", StringComparison.Ordinal)
            && benim.Contains("d-none d-md-block", StringComparison.Ordinal)
            && benim.Contains("fc-mobile-item-card", StringComparison.Ordinal)
            && !benim.Contains("fs-sm-4", StringComparison.Ordinal),
            "Ilanlar/Benim.cshtml mobil kart görünümü sunmalı ve geçersiz fs-sm-4 sınıfı içermemelidir.");

        var adminIndex = ReadWebFile("Views", "Admin", "Index.cshtml");
        Require(adminIndex.Contains("d-md-none", StringComparison.Ordinal)
            && adminIndex.Contains("d-none d-md-block", StringComparison.Ordinal)
            && adminIndex.Contains("fc-stat-grid", StringComparison.Ordinal)
            && adminIndex.Contains("fc-icon-touch-btn", StringComparison.Ordinal),
            "Admin/Index.cshtml mobil şikâyet kartları, 2x2 istatistik ızgarası ve 40px kategori buton hedefleri sunmalıdır.");

        // 5. Detay.cshtml sekme başlığı, çift uyarı olmaması, rozet sarmalama ve uzun kelime kırpma
        var detay = ReadWebFile("Views", "Ilanlar", "Detay.cshtml");
        Require(detay.Contains("ViewData[\"Title\"]", StringComparison.Ordinal)
            && detay.Contains("fc-break-word", StringComparison.Ordinal)
            && !detay.Contains("TempData[\"SuccessMessage\"]", StringComparison.Ordinal)
            && !detay.Contains("TempData[\"ErrorMessage\"]", StringComparison.Ordinal),
            "Ilanlar/Detay.cshtml sayfa başlığı atamalı, taşma koruması içermeli ve _Layout ile çift uyarı üretmemelidir.");
        Require(detay.Contains("text-wrap text-start fc-break-word", StringComparison.Ordinal)
            && detay.Contains("d-flex flex-wrap align-items-center gap-2\">\r\n                                        <span class=\"fw-bold text-dark\">Buluşmaya Katılım", StringComparison.Ordinal)
            || detay.Contains("d-flex flex-wrap align-items-center gap-2\">\n                                        <span class=\"fw-bold text-dark\">Buluşmaya Katılım", StringComparison.Ordinal),
            "Ilanlar/Detay.cshtml katılımcı ve katılım başlığı rozetlerinde sarmalama kullanmalıdır.");

        // 6. Profile.cshtml canlı ilan bağlantısı ve mobil profil başlık uyumu
        var profile = ReadWebFile("Views", "Account", "Profile.cshtml");
        Require(!profile.Contains("asp-controller=\"Home\" asp-action=\"Ads\"", StringComparison.Ordinal)
            && profile.Contains("asp-controller=\"Ilanlar\" asp-action=\"Index\"", StringComparison.Ordinal)
            && profile.Contains("asp-controller=\"Ilanlar\" asp-action=\"Benim\"", StringComparison.Ordinal),
            "Account/Profile.cshtml eski statik Home/Ads yerine canlı Ilanlar/Index ve Ilanlar/Benim bağlantılarını kullanmalıdır.");
        Require(profile.Contains("fc-profile-stats", StringComparison.Ordinal)
            && profile.Contains("flex-shrink-0", StringComparison.Ordinal),
            "Account/Profile.cshtml dar ekranda avatar ve istatistik kartı kırılımlarını korumalıdır.");

        // 7. Plan.cshtml, AccessDenied.cshtml ve Bildir.cshtml mobil uyumu + geçerli Bootstrap 5 sınıfları
        var plan = ReadWebFile("Views", "Home", "Plan.cshtml");
        Require(!plan.Contains("table-primary-subtle", StringComparison.Ordinal)
            && plan.Contains("d-flex flex-wrap align-items-center gap-2 mb-2", StringComparison.Ordinal)
            && plan.Contains("d-flex flex-wrap justify-content-between align-items-center gap-2", StringComparison.Ordinal),
            "Home/Plan.cshtml geçersiz table-primary-subtle içermemeli ve rozet satırlarında flex-wrap kullanmalıdır.");

        var accessDenied = ReadWebFile("Views", "Account", "AccessDenied.cshtml");
        Require(accessDenied.Contains("p-3 p-sm-4 p-md-5", StringComparison.Ordinal)
            && accessDenied.Contains("d-flex flex-wrap justify-content-center gap-2", StringComparison.Ordinal),
            "Account/AccessDenied.cshtml dar ekran boşluk ve buton sarmalaması içermelidir.");

        var bildir = ReadWebFile("Views", "IlanBildirimleri", "Bildir.cshtml");
        Require(bildir.Contains("p-3 p-sm-4", StringComparison.Ordinal)
            && bildir.Contains("fc-break-word", StringComparison.Ordinal)
            && bildir.Contains("fc-touch-btn", StringComparison.Ordinal),
            "IlanBildirimleri/Bildir.cshtml dar ekran boşluk, başlık kırpma ve dokunmatik hedef içermelidir.");

        Console.WriteLine("PASS: Tüm Hafta 8 mobil ekran uyumu ve akış kontrolleri (responsive.css, navbar, filtre hapları, mobil kart görünümleri, sekme başlığı, çift uyarı önlemi ve profil/plan/yetki/bildirim ekranları) başarıyla doğrulandı.");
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
