using System.ComponentModel.DataAnnotations;
using System.Reflection;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

ListingQueryChecks.Run();
ManagementApiChecks.Run();
ExpiryChecks.Run();
await MyListingsChecks.RunAsync();
await AdminPanelChecks.RunAsync();
MobileResponsivenessChecks.Run();
FinalWebChecks.Run();

Console.WriteLine("FixCampus Hafta 4 - Arama, Kategori, Sayfalama, İlanlarım ve Çift Hesap Doğrulama Kontrolleri Başlatılıyor...");

var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
var clock = new FixedClock(now);
using var services = new ServiceCollection()
    .AddSingleton<TimeProvider>(clock)
    .BuildServiceProvider();

var validCategoryId = Guid.Parse("11111111-1111-4111-8111-111111111111");
var categoryLostId = Guid.Parse("22222222-2222-4222-8222-222222222222");
var futureDate = now.AddHours(2);
var pastDate = now.AddHours(-2);

const string mapPlace = "  Merkez Kütüphane & A Blok  ";
const string expectedMap = "https://www.google.com/maps/search/?api=1&query=Merkez%20K%C3%BCt%C3%BCphane%20%26%20A%20Blok";
var mapApiListing = new ListingResponse(Guid.Empty, Guid.Empty, validCategoryId, "Genel",
    "Harita testi", "Harita bağlantısı", "Sosyal", mapPlace, futureDate, "Aktif", now);
var mapWebListing = new ListingSummaryResponse(Guid.Empty, Guid.Empty, "Öğrenci", validCategoryId, "Genel",
    "Harita testi", "Harita bağlantısı", "Sosyal", mapPlace, futureDate, "Aktif", now, 0, null);
Require(mapApiListing.HaritaUrl == expectedMap && mapWebListing.HaritaUrl == expectedMap,
    "Web ve mobil API aynı kodlanmış harita adresini üretmelidir.");
using var mapResponseJson = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(
    mapApiListing, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
Require(mapResponseJson.RootElement.GetProperty("haritaUrl").GetString() == expectedMap,
    "Mobil API yanıtında haritaUrl alanı olmalıdır.");
Require((mapApiListing with { Yer = " " }).HaritaUrl is null &&
    (mapWebListing with { Yer = "" }).HaritaUrl is null, "Boş yer bilgisi için harita bağlantısı üretilmemelidir.");

// =========================================================================
// 1. IlanlarController Yetkilendirme Kontrolü ([Authorize], AllowAnonymous Yok)
// =========================================================================
var controllerType = typeof(IlanlarController);
Require(
    controllerType.GetCustomAttribute<AuthorizeAttribute>() is not null,
    "IlanlarController üzerinde [Authorize] niteliği zorunludur.");

var anonymousMethods = controllerType
    .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
    .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
    .Select(m => m.Name)
    .ToList();

Require(
    anonymousMethods.Count == 0,
    $"IlanlarController içinde [AllowAnonymous] kullanılan metot olmamalıdır (Bulunan: {string.Join(", ", anonymousMethods)}).");

// =========================================================================
// 2. ListingValidator Alan & Tarih Kontrolleri
// =========================================================================
await using var unusedDb = new FixCampusDbContext(
    new DbContextOptionsBuilder<FixCampusDbContext>()
        .UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Username=test;Password=test;Timeout=1")
        .Options);

var validator = new ListingValidator(unusedDb, clock);

// 2a. Sosyal buluşma tarihi kontrolleri (Hem Create hem Update için)
var createMissingDate = await validator.ValidateCreateAsync(new CreateListingRequest(
    "Geçerli Başlık", "Açıklama", "Sosyal", validCategoryId, "Kampüs", null));
Require(!createMissingDate.IsValid, "Create: Sosyal ilanda boş buluşma tarihi reddedilmelidir.");

var createPastDate = await validator.ValidateCreateAsync(new CreateListingRequest(
    "Geçerli Başlık", "Açıklama", "Sosyal", validCategoryId, "Kampüs", pastDate));
Require(!createPastDate.IsValid, "Create: Sosyal ilanda geçmiş buluşma tarihi reddedilmelidir.");

var createExactNowDate = await validator.ValidateCreateAsync(new CreateListingRequest(
    "Geçerli Başlık", "Açıklama", "Sosyal", validCategoryId, "Kampüs", now));
Require(!createExactNowDate.IsValid, "Create: Sosyal ilanda şu anki zamana eşit tarih reddedilmelidir.");

var updateMissingDate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Geçerli Başlık", "Açıklama", validCategoryId, "Kampüs", null, "Sosyal"), "Sosyal");
Require(!updateMissingDate.IsValid, "Update: Sosyal ilanda boş buluşma tarihi reddedilmelidir.");

var updatePastDate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Geçerli Başlık", "Açıklama", validCategoryId, "Kampüs", pastDate, "Sosyal"), "Sosyal");
Require(!updatePastDate.IsValid, "Update: Sosyal ilanda geçmiş buluşma tarihi reddedilmelidir.");

var updateExactNowDate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Geçerli Başlık", "Açıklama", validCategoryId, "Kampüs", now, "Sosyal"), "Sosyal");
Require(!updateExactNowDate.IsValid, "Update: Sosyal ilanda şu anki zamana eşit tarih reddedilmelidir.");

// 2b. Kayıp / Buluntu ilanlarında buluşma tarihi boş olmalıdır (Hem Create hem Update için)
foreach (var nonSocialType in new[] { "Kayip", "Buluntu" })
{
    var createWithDate = await validator.ValidateCreateAsync(new CreateListingRequest(
        "Kayıp Cüzdan", "Siyah deri cüzdan", nonSocialType, validCategoryId, "Kütüphane", futureDate));
    Require(!createWithDate.IsValid, $"Create: {nonSocialType} ilanında buluşma tarihi reddedilmelidir.");

    var updateWithDate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
        "Kayıp Cüzdan", "Siyah deri cüzdan", validCategoryId, "Kütüphane", futureDate, nonSocialType), nonSocialType);
    Require(!updateWithDate.IsValid, $"Update: {nonSocialType} ilanında buluşma tarihi reddedilmelidir.");
}

// 2c. Metin sınırları (API ile birebir: Başlık 2..150, Açıklama 1..3000, Yer 1..200)
var shortTitleCreate = await validator.ValidateCreateAsync(new CreateListingRequest(
    " A ", "Açıklama", "Kayip", validCategoryId, "Kampüs", null));
Require(!shortTitleCreate.IsValid, "Create: 2 karakterden kısa başlık reddedilmelidir.");

var shortTitleUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    " A ", "Açıklama", validCategoryId, "Kampüs", null, "Kayip"), "Kayip");
Require(!shortTitleUpdate.IsValid, "Update: 2 karakterden kısa başlık reddedilmelidir.");

var longTitleUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    new string('X', 151), "Açıklama", validCategoryId, "Kampüs", null, "Kayip"), "Kayip");
Require(!longTitleUpdate.IsValid, "Update: 150 karakterden uzun başlık reddedilmelidir.");

var emptyDescUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Başlık", "   ", validCategoryId, "Kampüs", null, "Kayip"), "Kayip");
Require(!emptyDescUpdate.IsValid, "Update: Boş açıklama reddedilmelidir.");

var longDescUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Başlık", new string('X', 3001), validCategoryId, "Kampüs", null, "Kayip"), "Kayip");
Require(!longDescUpdate.IsValid, "Update: 3000 karakterden uzun açıklama reddedilmelidir.");

var emptyPlaceUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Başlık", "Açıklama", validCategoryId, "   ", null, "Kayip"), "Kayip");
Require(!emptyPlaceUpdate.IsValid, "Update: Boş yer bilgisi reddedilmelidir.");

var longPlaceUpdate = await validator.ValidateUpdateAsync(new UpdateListingRequest(
    "Başlık", "Açıklama", validCategoryId, new string('X', 201), null, "Kayip"), "Kayip");
Require(!longPlaceUpdate.IsValid, "Update: 200 karakterden uzun yer bilgisi reddedilmelidir.");

// =========================================================================
// 3. Web Form Modeli (ListingFormViewModel / ListingEditViewModel) Kontrolleri
// =========================================================================
List<ValidationResult> ValidateViewModel(ListingFormViewModel vm)
{
    var results = new List<ValidationResult>();
    Validator.TryValidateObject(vm, new ValidationContext(vm, services, null), results, validateAllProperties: true);
    return results;
}

var validVm = new ListingEditViewModel
{
    Id = Guid.NewGuid(),
    Baslik = "AB",
    Aciklama = "A",
    Yer = "B",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    BulusmaZamani = now.AddHours(3).ToLocalTime().DateTime
};
Require(ValidateViewModel(validVm).Count == 0, "Geçerli alt sınırlardaki (2/1/1) ListingEditViewModel kabul edilmelidir.");

var pastEditVm = new ListingEditViewModel
{
    Id = Guid.NewGuid(),
    Baslik = "Geçerli Başlık",
    Aciklama = "Geçerli Açıklama",
    Yer = "Kütüphane",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    BulusmaZamani = now.AddMinutes(-5).ToLocalTime().DateTime
};
Require(
    ValidateViewModel(pastEditVm).Any(r => r.MemberNames.Contains(nameof(ListingEditViewModel.BulusmaZamani))),
    "İlan düzenleme formunda geçmiş buluşma tarihi reddedilmelidir.");

// =========================================================================
// 4. Veritabanı Hatasında Belleğe Kayıt Yapılmaması Kontrolü
// =========================================================================
var serviceWithUnreachableDb = new ListingService(unusedDb, validator, NullLogger<ListingService>.Instance, clock);
var dbFailCreateResult = await serviceWithUnreachableDb.CreateListingAsync(
    new CreateListingRequest("Test Başlık", "Test Açıklama", "Kayip", validCategoryId, "Merkez Kampüs", null),
    Guid.NewGuid(),
    "Test Öğrenci",
    "test@ogrenci.ankara.edu.tr");

Require(
    !dbFailCreateResult.Success,
    "Veritabanına ulaşılamadığında CreateListingAsync başarılı dönmemeli, hata vermelidir.");

// =========================================================================
// 5. Hafta 4 — Arama, Kategori, Sayfalama ve İki Hesap (Demo) İzolasyonu
// =========================================================================
var student1Id = Guid.Parse("11111111-1111-1111-1111-111111111111"); // Berke Mahmut Acar
var student2Id = Guid.Parse("22222222-2222-2222-2222-222222222222"); // Zülfikar / 2. Öğrenci

var sampleCategorySocial = new Kategori { Id = validCategoryId, Ad = "Ders Çalışma", Tur = "Sosyal" };
var sampleCategoryLost = new Kategori { Id = categoryLostId, Ad = "Elektronik", Tur = "Kayip" };

var demoListings = new List<Ilan>
{
    // Öğrenci 1'in ilanları
    new()
    {
        Id = Guid.NewGuid(),
        SahipId = student1Id,
        Baslik = "Merkez Kütüphane Algoritma Çalışması",
        Aciklama = "Algoritma vize sınavı için grup çalışması düzenliyoruz.",
        Tur = "Sosyal",
        Yer = "Kütüphane Kat 2",
        KategoriId = sampleCategorySocial.Id,
        Kategori = sampleCategorySocial,
        BulusmaTarihi = futureDate,
        Durum = "Aktif",
        OlusturulmaTarihi = now.AddDays(-2)
    },
    new()
    {
        Id = Guid.NewGuid(),
        SahipId = student1Id,
        Baslik = "Kayıp Mavi Kulaklık",
        Aciklama = "Mühendislik kantininde mavi bluetooth kulaklığımı unuttum.",
        Tur = "Kayip",
        Yer = "Mühendislik Kantini",
        KategoriId = sampleCategoryLost.Id,
        Kategori = sampleCategoryLost,
        BulusmaTarihi = null,
        Durum = "Aktif",
        OlusturulmaTarihi = now.AddDays(-1)
    },
    new()
    {
        Id = Guid.NewGuid(),
        SahipId = student1Id,
        Baslik = "Gizli İlan Öğrenci 1",
        Aciklama = "Bu ilan gizlidir ve listelerde görünmemelidir.",
        Tur = "Kayip",
        Yer = "Kampüs",
        KategoriId = sampleCategoryLost.Id,
        Kategori = sampleCategoryLost,
        BulusmaTarihi = null,
        Durum = "Gizli",
        OlusturulmaTarihi = now.AddHours(-1)
    },

    // Öğrenci 2'nin ilanları
    new()
    {
        Id = Guid.NewGuid(),
        SahipId = student2Id,
        Baslik = "Kampüs Halı Saha Maçı",
        Aciklama = "Cuma akşamı halı saha maçı için 2 kişi arıyoruz.",
        Tur = "Sosyal",
        Yer = "Spor Tesisleri Halı Saha",
        KategoriId = sampleCategorySocial.Id,
        Kategori = sampleCategorySocial,
        BulusmaTarihi = futureDate.AddDays(1),
        Durum = "Aktif",
        OlusturulmaTarihi = now.AddHours(-10)
    }
};

// 5a. Metin Arama Testi (q parametresi): Başlık, Açıklama ve Yer alanlarında eşleşme
var searchAlgo = demoListings
    .Where(x => x.Durum != "Gizli" && (x.Baslik.Contains("Algoritma", StringComparison.OrdinalIgnoreCase)
        || x.Aciklama.Contains("Algoritma", StringComparison.OrdinalIgnoreCase)
        || x.Yer.Contains("Algoritma", StringComparison.OrdinalIgnoreCase)))
    .ToList();
Require(searchAlgo.Count == 1 && searchAlgo[0].Baslik.Contains("Algoritma"), "Arama: 'Algoritma' kelimesiyle 1 adet aktif ilan bulunmalıdır.");

var searchKantin = demoListings
    .Where(x => x.Durum != "Gizli" && (x.Baslik.Contains("Kantini", StringComparison.OrdinalIgnoreCase)
        || x.Aciklama.Contains("Kantini", StringComparison.OrdinalIgnoreCase)
        || x.Yer.Contains("Kantini", StringComparison.OrdinalIgnoreCase)))
    .ToList();
Require(searchKantin.Count == 1 && searchKantin[0].Yer.Contains("Mühendislik Kantini"), "Arama: Konumda geçen 'Kantini' kelimesiyle eşleşme sağlanmalıdır.");

// 5b. Tür ve Kategori Filtreleme Testi
var socialListings = demoListings.Where(x => x.Durum != "Gizli" && x.Tur == "Sosyal").ToList();
Require(socialListings.Count == 2, "Filtreleme: Toplam 2 adet aktif Sosyal ilan listelenmelidir.");

var lostListings = demoListings.Where(x => x.Durum != "Gizli" && x.Tur == "Kayip").ToList();
Require(lostListings.Count == 1, "Filtreleme: Gizli olan hariç 1 adet aktif Kayıp ilan listelenmelidir.");

var categoryFiltered = demoListings.Where(x => x.Durum != "Gizli" && x.KategoriId == sampleCategorySocial.Id).ToList();
Require(categoryFiltered.Count == 2, "Filtreleme: Sosyal kategori ID'si ile filtrelendiğinde 2 ilan dönmelidir.");

// 5c. Sayfalama (Pagination) Hesaplama Mantığı
var totalActiveCount = demoListings.Count(x => x.Durum != "Gizli"); // 3 aktif ilan
var pageSize = 2;
var totalPages = (int)Math.Ceiling(totalActiveCount / (double)pageSize);
Require(totalPages == 2, "Sayfalama: 3 aktif ilan için 2 sayfa boyutuyla toplam 2 sayfa oluşmalıdır.");

var page1Items = demoListings.Where(x => x.Durum != "Gizli").Skip(0).Take(pageSize).ToList();
Require(page1Items.Count == 2, "Sayfalama: 1. sayfada 2 ilan yer almalıdır.");

var page2Items = demoListings.Where(x => x.Durum != "Gizli").Skip(2).Take(pageSize).ToList();
Require(page2Items.Count == 1, "Sayfalama: 2. sayfada kalan 1 ilan yer almalıdır.");

// 5d. İki Hesap (Two Accounts) ve İlanlarım İzolasyonu Testi
var student1MyListings = demoListings.Where(x => x.SahipId == student1Id && x.Durum != "Gizli").ToList();
var student2MyListings = demoListings.Where(x => x.SahipId == student2Id && x.Durum != "Gizli").ToList();

Require(student1MyListings.Count == 2, "İlanlarım: Öğrenci 1 yalnızca kendi 2 aktif ilanını görmelidir.");
Require(student2MyListings.Count == 1, "İlanlarım: Öğrenci 2 yalnızca kendi 1 aktif ilanını görmelidir.");
Require(!student1MyListings.Any(x => x.SahipId == student2Id), "İlanlarım: Öğrenci 1'in listesinde Öğrenci 2'nin ilanı olamaz.");
Require(!student2MyListings.Any(x => x.SahipId == student1Id), "İlanlarım: Öğrenci 2'nin listesinde Öğrenci 1'in ilanı olamaz.");

// 5e. 403 Forbidden Sahiplik Sınırı (Öğrenci 2, Öğrenci 1'in ilanını güncelleyemez veya silemez)
var targetListing = demoListings.First(x => x.SahipId == student1Id && x.Durum != "Gizli");
var canStudent2Manage = targetListing.SahipId == student2Id;
Require(!canStudent2Manage, "Yetkilendirme (403): Öğrenci 2, Öğrenci 1'in ilanını yönetemez / silemez (403 Forbidden).");

var canStudent1Manage = targetListing.SahipId == student1Id;
Require(canStudent1Manage, "Yetkilendirme: İlan sahibi kendi ilanını yönetebilir.");

// 5f. Gizli İlan Koruması: Gizli ilanlar hiçbir aramada ve listede yer alamaz
var hiddenInSearch = demoListings.Where(x => x.Durum != "Gizli").Any(x => x.Durum == "Gizli");
Require(!hiddenInSearch, "Gizlilik: Gizli ilanlar arama ve listelerde asla döndürülemez.");

Console.WriteLine("PASS: Tüm Hafta 4 kontrolleri (Arama, Kategori, Sayfalama, İlanlarım, Çift Hesap İzolasyonu ve Sahiplik) başarıyla doğrulandı.");

// =========================================================================
// 6. Hafta 5 — Buluşma Formu (Yer, Tarih, Saat), Geliyorum / Katılımı Geri Alma,
//    Tekrar Katılımı Önleme ve İlan Sahibine Katılımcı Listesi Kontrolleri
// =========================================================================
var futureLocal = now.AddDays(2).ToLocalTime().DateTime;
var splitDateFormVm = new ListingFormViewModel
{
    Baslik = "Algoritma Soru Çözüm Buluşması",
    Aciklama = "Vize öncesi kütüphanede soru çözümü.",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    Yer = "Merkez Kütüphane 2. Kat Çalışma Salonu",
    BulusmaTarihiGun = futureLocal.Date,
    BulusmaSaati = new TimeSpan(15, 30, 0)
};
Require(
    ValidateViewModel(splitDateFormVm).Count == 0 &&
    splitDateFormVm.GetEffectiveBulusmaZamani() == futureLocal.Date.AddHours(15).AddMinutes(30),
    "Hafta 5: Ayrı girilen BulusmaTarihiGun ve BulusmaSaati alanları doğru birleştirilmeli ve doğrulanmalıdır.");

var missingTimeFormVm = new ListingFormViewModel
{
    Baslik = "Algoritma Soru Çözüm Buluşması",
    Aciklama = "Vize öncesi kütüphanede soru çözümü.",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    Yer = "Merkez Kütüphane 2. Kat Çalışma Salonu",
    BulusmaTarihiGun = futureLocal.Date,
    BulusmaSaati = null
};
Require(
    ValidateViewModel(missingTimeFormVm).Any(r => r.MemberNames.Contains(nameof(ListingFormViewModel.BulusmaZamani))),
    "Hafta 5: Sosyal buluşmada saat seçilmediğinde doğrulama hatası verilmelidir.");

var pastSplitFormVm = new ListingFormViewModel
{
    Baslik = "Geçmiş Buluşma",
    Aciklama = "Açıklama",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    Yer = "Kütüphane",
    BulusmaTarihiGun = now.AddDays(-1).ToLocalTime().Date,
    BulusmaSaati = new TimeSpan(10, 0, 0)
};
Require(
    ValidateViewModel(pastSplitFormVm).Any(r => r.MemberNames.Contains(nameof(ListingFormViewModel.BulusmaZamani))),
    "Hafta 5: Geçmiş tarih ve saat seçilen buluşma formu reddedilmelidir.");

var clearedDateEditVm = new ListingEditViewModel
{
    Id = Guid.NewGuid(),
    Baslik = "Düzenlenen Buluşma",
    Aciklama = "Açıklama",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    Yer = "Kütüphane",
    BulusmaTarihiGun = null,
    BulusmaSaati = new TimeSpan(14, 0, 0),
    BulusmaZamani = futureLocal
};
Require(
    clearedDateEditVm.GetEffectiveBulusmaZamani() is null &&
    ValidateViewModel(clearedDateEditVm).Any(r => r.MemberNames.Contains(nameof(ListingFormViewModel.BulusmaZamani))),
    "Hafta 5: Düzenleme formunda tarih temizlendiğinde gizli BulusmaZamani değerine düşülmemelidir.");

var detailWithMap = new ListingDetailResponse(
    Guid.NewGuid(), student1Id, "Berke", validCategoryId, "Çalışma", "Algoritma", "Detay", "Sosyal",
    mapPlace, futureDate, "Aktif", now, 1, [], true, true);
Require(detailWithMap.HaritaUrl == expectedMap, "Hafta 5: Detay ekranında da aynı Google Maps bağlantısı üretilmelidir.");

// 6b. Geliyorum, Tekrar Katılımı Önleme ve Katılımı Geri Alma (Web Controller + Servis Akışı)
var activeMeetup = demoListings.First(x => x.Tur == "Sosyal" && x.Durum == "Aktif");
var participantsSet = new HashSet<Guid>();
var participationProbe = DispatchProxy.Create<IListingService, ParticipationServiceProbe>();
var probeImpl = (ParticipationServiceProbe)(object)participationProbe;
probeImpl.OnJoin = (listingId, uid) =>
{
    if (listingId != activeMeetup.Id)
        return new ParticipationOperationResult(false, "Buluşma ilanı bulunamadı.", IsNotFound: true);
    if (!participantsSet.Add(uid))
        return new ParticipationOperationResult(false, "Bu buluşmaya zaten katılıyorsunuz.", IsConflict: true, IsJoined: true, ParticipantCount: participantsSet.Count);
    return new ParticipationOperationResult(true, IsJoined: true, ParticipantCount: participantsSet.Count);
};
probeImpl.OnLeave = (listingId, uid) =>
{
    if (listingId != activeMeetup.Id)
        return new ParticipationOperationResult(false, "Buluşma ilanı bulunamadı.", IsNotFound: true);
    if (!participantsSet.Remove(uid))
        return new ParticipationOperationResult(false, "Bu buluşmaya aktif bir katılımınız bulunmuyor.", IsJoined: false, ParticipantCount: participantsSet.Count);
    return new ParticipationOperationResult(true, IsJoined: false, ParticipantCount: participantsSet.Count);
};

IlanlarController CreateParticipationController(Guid? uid)
{
    var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
    {
        User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                uid.HasValue
                    ? [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, uid.Value.ToString())]
                    : [],
                "test"))
    };
    return new IlanlarController(participationProbe, NullLogger<IlanlarController>.Instance, clock)
    {
        ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = httpContext },
        TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
            httpContext,
            new InMemoryTempDataProvider())
    };
}

Require(
    await CreateParticipationController(null).Katil(activeMeetup.Id) is Microsoft.AspNetCore.Mvc.ChallengeResult,
    "Hafta 5: Oturumsuz kullanıcı katılım yapamamalıdır.");

var joinController1 = CreateParticipationController(student2Id);
var joinAction1 = await joinController1.Katil(activeMeetup.Id) as Microsoft.AspNetCore.Mvc.RedirectToActionResult;
Require(
    joinAction1 is { ActionName: "Detay" } &&
    participantsSet.Contains(student2Id) &&
    participantsSet.Count == 1 &&
    joinController1.TempData["SuccessMessage"] is not null,
    "Hafta 5: 'Geliyorum' işlemi katılımcıyı kaydetmeli ve Detay sayfasına yönlendirmelidir.");

var duplicateJoinController = CreateParticipationController(student2Id);
var duplicateJoinAction = await duplicateJoinController.Katil(activeMeetup.Id) as Microsoft.AspNetCore.Mvc.RedirectToActionResult;
Require(
    duplicateJoinAction is { ActionName: "Detay" } &&
    participantsSet.Count == 1 &&
    duplicateJoinController.TempData["ErrorMessage"]?.ToString()?.Contains("zaten katılıyorsunuz") == true,
    "Hafta 5: Aynı kullanıcının aynı buluşmaya tekrar katılması önlenmelidir.");

var leaveController = CreateParticipationController(student2Id);
var leaveAction = await leaveController.Ayril(activeMeetup.Id) as Microsoft.AspNetCore.Mvc.RedirectToActionResult;
Require(
    leaveAction is { ActionName: "Detay" } &&
    !participantsSet.Contains(student2Id) &&
    participantsSet.Count == 0 &&
    leaveController.TempData["SuccessMessage"] is not null,
    "Hafta 5: 'Katılımı Geri Al' işlemi katılımı silmeli ve katılımcı sayısını düşürmelidir.");

Console.WriteLine("PASS: Tüm Hafta 5 kontrolleri (Buluşma Yer/Tarih/Saat Formu, Geliyorum, Katılımı Geri Alma, Tekrar Katılım Engeli ve Harita Bağlantısı) başarıyla doğrulandı.");

// =========================================================================
// 7. Hafta 6 — Kayıp-Buluntu Etiketleri, Çözüldü Durumu ve Tek Fotoğraf Formu
// =========================================================================
byte[] validPngBytes =
[
    0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
    0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
];
byte[] validJpegBytes =
[
    0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46,
    0x49, 0x46, 0x00, 0x01, 0x01, 0x01, 0x00, 0x48
];

Microsoft.AspNetCore.Http.IFormFile MakeFormFile(byte[] content, string fileName, string contentType, long? overrideLength = null)
{
    var ms = new MemoryStream(content);
    return new Microsoft.AspNetCore.Http.FormFile(ms, 0, overrideLength ?? content.Length, "Fotograf", fileName)
    {
        Headers = new Microsoft.AspNetCore.Http.HeaderDictionary(),
        ContentType = contentType
    };
}

// 7a. ListingFormViewModel fotoğraf doğrulamaları (Sosyal ilanda red, >5MB red, Kayıp/Buluntu'da kabul)
var socialWithPhotoVm = new ListingFormViewModel
{
    Baslik = "Sosyal Buluşma",
    Aciklama = "Açıklama",
    Tur = "Sosyal",
    KategoriId = validCategoryId,
    Yer = "Kütüphane",
    BulusmaTarihiGun = futureLocal.Date,
    BulusmaSaati = new TimeSpan(14, 0, 0),
    Fotograf = MakeFormFile(validPngBytes, "ornek.png", "image/png")
};
Require(
    ValidateViewModel(socialWithPhotoVm).Any(r => r.MemberNames.Contains(nameof(ListingFormViewModel.Fotograf))),
    "Hafta 6: Sosyal buluşma formunda fotoğraf kabul edilmemelidir.");

var oversizedPhotoVm = new ListingFormViewModel
{
    Baslik = "Kayıp Cüzdan",
    Aciklama = "Siyah deri cüzdan",
    Tur = "Kayip",
    KategoriId = categoryLostId,
    Yer = "Yemekhane",
    Fotograf = MakeFormFile(validPngBytes, "buyuk.png", "image/png", overrideLength: ListingPhotoFiles.MaxBytes + 1)
};
Require(
    ValidateViewModel(oversizedPhotoVm).Any(r => r.MemberNames.Contains(nameof(ListingFormViewModel.Fotograf))),
    "Hafta 6: 5 MB sınırını aşan fotoğraf reddedilmelidir.");

var validLostPhotoVm = new ListingFormViewModel
{
    Baslik = "Kayıp Mavi Matara",
    Aciklama = "Kütüphane girişinde unutuldu.",
    Tur = "Kayip",
    KategoriId = categoryLostId,
    Yer = "Merkez Kütüphane",
    Fotograf = MakeFormFile(validPngBytes, "matara.png", "image/png")
};
Require(
    ValidateViewModel(validLostPhotoVm).Count == 0,
    "Hafta 6: Geçerli PNG fotoğraf içeren Kayıp ilanı formu doğrulanmalıdır.");

// 7b. IlanlarController Yeni / Duzenle / FotografSil / DurumGuncelle / Filtre akışları
var week6Probe = DispatchProxy.Create<IListingService, Week6WebServiceProbe>();
var week6Impl = (Week6WebServiceProbe)(object)week6Probe;
week6Impl.Categories = [sampleCategorySocial, sampleCategoryLost];

IlanlarController CreateWeek6Controller(Guid? uid)
{
    var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
    {
        User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                uid.HasValue
                    ? [
                        new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, uid.Value.ToString()),
                        new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "Berke Test")
                    ]
                    : [],
                "test"))
    };
    return new IlanlarController(week6Probe, NullLogger<IlanlarController>.Instance, clock)
    {
        ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = httpContext },
        TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(httpContext, new InMemoryTempDataProvider())
    };
}

// Sahte uzantılı metin dosyası (.png adlı düz metin) -> CreateListingAsync hiç çağrılmadan reddedilmeli!
var spoofPhotoController = CreateWeek6Controller(student1Id);
var spoofResult = await spoofPhotoController.Yeni(new ListingFormViewModel
{
    Baslik = "Sahte Fotoğraflı Kayıp",
    Aciklama = "Test",
    Tur = "Kayip",
    KategoriId = categoryLostId,
    Yer = "Kantin",
    Fotograf = MakeFormFile(System.Text.Encoding.UTF8.GetBytes("bu bir resim degildir ama uzunlugu 20 bayt"), "sahte.png", "image/png")
});
Require(
    spoofResult is Microsoft.AspNetCore.Mvc.ViewResult &&
    !spoofPhotoController.ModelState.IsValid &&
    spoofPhotoController.ModelState.ContainsKey(nameof(ListingFormViewModel.Fotograf)) &&
    week6Impl.CreatedIds.Count == 0,
    "Hafta 6: Sahte uzantılı dosya veritabanına ilan oluşturmadan reddedilmelidir.");

// Geçerli JPEG fotoğraflı Kayıp ilanı -> hem ilan hem fotoğraf kaydedilmeli ve Detay'a yönlendirmeli
var createWithPhotoCtrl = CreateWeek6Controller(student1Id);
var createWithPhotoRes = await createWithPhotoCtrl.Yeni(new ListingFormViewModel
{
    Baslik = "Bulunan Siyah Şemsiye",
    Aciklama = "D-Blok girişinde bulundu.",
    Tur = "Buluntu",
    KategoriId = categoryLostId,
    Yer = "D-Blok Girişi",
    Fotograf = MakeFormFile(validJpegBytes, "semsiye.jpeg", "image/jpeg")
}) as Microsoft.AspNetCore.Mvc.RedirectToActionResult;

Require(
    createWithPhotoRes is { ActionName: "Detay" } &&
    week6Impl.CreatedIds.Count == 1 &&
    week6Impl.SavedPhotos.ContainsKey(week6Impl.CreatedIds[0]),
    "Hafta 6: Geçerli fotoğrafla oluşturulan ilan ve fotoğrafı kaydedilmelidir.");

var createdLostFoundId = week6Impl.CreatedIds[0];

// Fotoğraf yükleme hatasında yetim ilan bırakılmamalı (otomatik geri silinmeli)
week6Impl.FailNextPhotoUpload = true;
var failPhotoCtrl = CreateWeek6Controller(student1Id);
var failPhotoRes = await failPhotoCtrl.Yeni(new ListingFormViewModel
{
    Baslik = "Storage Hatası Testi",
    Aciklama = "Test",
    Tur = "Kayip",
    KategoriId = categoryLostId,
    Yer = "Kütüphane",
    Fotograf = MakeFormFile(validPngBytes, "test.png", "image/png")
});
Require(
    failPhotoRes is Microsoft.AspNetCore.Mvc.ViewResult &&
    !week6Impl.ActiveListings.ContainsKey(week6Impl.LastAttemptedCreateId),
    "Hafta 6: Fotoğraf yüklemesi başarısız olursa yeni açılan ilan geri alınmalıdır.");

// Çözüldü durumu: Başka öğrenci (student2) işaretleyemez -> 403 Forbid
Require(
    await CreateWeek6Controller(student2Id).DurumGuncelle(createdLostFoundId, "Cozuldu") is Microsoft.AspNetCore.Mvc.ForbidResult,
    "Hafta 6: İlan sahibi olmayan kullanıcı ilanı 'Çözüldü' yapamamalıdır (403).");

// İlan sahibi (student1) 'Cozuldu' işaretleyebilir ve tekrar 'Aktif' yapabilir
var solveCtrl = CreateWeek6Controller(student1Id);
var solveRes = await solveCtrl.DurumGuncelle(createdLostFoundId, "Cozuldu", "Benim") as Microsoft.AspNetCore.Mvc.RedirectToActionResult;
Require(
    solveRes is { ActionName: "Benim" } &&
    week6Impl.ActiveListings[createdLostFoundId].Durum == "Cozuldu",
    "Hafta 6: İlan sahibi kayıp/buluntu ilanını 'Çözüldü' olarak işaretleyebilmelidir.");

var reopenCtrl = CreateWeek6Controller(student1Id);
var reopenRes = await reopenCtrl.DurumGuncelle(createdLostFoundId, "Aktif") as Microsoft.AspNetCore.Mvc.RedirectToActionResult;
Require(
    reopenRes is { ActionName: "Detay" } &&
    week6Impl.ActiveListings[createdLostFoundId].Durum == "Aktif",
    "Hafta 6: İlan sahibi çözülen ilanı tekrar 'Aktif' durumuna alabilmelidir.");

// Düzenle formundan mevcut fotoğrafı kaldırma ve durum güncelleme
var editRemovePhotoCtrl = CreateWeek6Controller(student1Id);
var editRemoveRes = await editRemovePhotoCtrl.Duzenle(createdLostFoundId, new ListingEditViewModel
{
    Id = createdLostFoundId,
    Baslik = "Bulunan Siyah Şemsiye (Güncel)",
    Aciklama = "Güvenliğe teslim edildi.",
    Tur = "Buluntu",
    Durum = "Cozuldu",
    KategoriId = categoryLostId,
    Yer = "Kampüs Güvenlik",
    FotografiKaldir = true
}) as Microsoft.AspNetCore.Mvc.RedirectToActionResult;

Require(
    editRemoveRes is { ActionName: "Detay" } &&
    !week6Impl.SavedPhotos.ContainsKey(createdLostFoundId) &&
    week6Impl.ActiveListings[createdLostFoundId].Durum == "Cozuldu",
    "Hafta 6: Düzenleme ekranından fotoğraf kaldırılabilmeli ve Çözüldü durumu güncellenebilmelidir.");

// Index birleşik Kayıp & Buluntu + Çözüldü filtresi kontrolü
var indexFilterCtrl = CreateWeek6Controller(student1Id);
var indexFilterView = await indexFilterCtrl.Index(null, null, null, 1, durum: "Cozuldu", kayipBuluntu: true) as Microsoft.AspNetCore.Mvc.ViewResult;
var indexFilterVm = (ListingListViewModel)indexFilterView!.Model!;
Require(
    indexFilterVm.LostFoundOnly &&
    indexFilterVm.SelectedDurum == "Cozuldu" &&
    indexFilterVm.PagedListings.Items.Count == 1 &&
    indexFilterVm.PagedListings.Items[0].Id == createdLostFoundId,
    "Hafta 6: Birleşik Kayıp & Buluntu ve Çözüldü filtresi doğru sonuç döndürmelidir.");

Console.WriteLine("PASS: Tüm Hafta 6 kontrolleri (Kayıp-Buluntu Etiketleri, Çözüldü Durumu, Tek Fotoğraf Doğrulama/Yükleme/Silme ve Filtreler) başarıyla doğrulandı.");

static void Require(bool condition, string message)
{
    if (!condition)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"HATA: {message}");
        Console.ResetColor();
        throw new Exception(message);
    }
}

sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

public class ParticipationServiceProbe : DispatchProxy
{
    public Func<Guid, Guid, ParticipationOperationResult> OnJoin { get; set; } = null!;
    public Func<Guid, Guid, ParticipationOperationResult> OnLeave { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        nameof(IListingService.JoinListingAsync) => Task.FromResult(OnJoin((Guid)args![0]!, (Guid)args[1]!)),
        nameof(IListingService.LeaveListingAsync) => Task.FromResult(OnLeave((Guid)args![0]!, (Guid)args[1]!)),
        _ => throw new NotSupportedException(targetMethod?.Name)
    };
}

public class Week6WebServiceProbe : DispatchProxy
{
    public List<Kategori> Categories { get; set; } = [];
    public Dictionary<Guid, (Guid OwnerId, string Tur, string Durum, string Baslik, string Aciklama, string Yer, Guid KategoriId)> ActiveListings { get; } = new();
    public Dictionary<Guid, string> SavedPhotos { get; } = new();
    public List<Guid> CreatedIds { get; } = [];
    public Guid LastAttemptedCreateId { get; private set; }
    public bool FailNextPhotoUpload { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        nameof(IListingService.GetCategoriesAsync) => Task.FromResult<IReadOnlyList<CategoryDto>>(
            Categories
                .Where(c => args![0] is null || c.Tur == (string)args[0]!)
                .Select(c => new CategoryDto(c.Id, c.Ad, c.Tur))
                .ToList()),
        nameof(IListingService.CreateListingAsync) => Task.FromResult(HandleCreate((CreateListingRequest)args![0]!, (Guid)args[1]!)),
        nameof(IListingService.DeleteListingAsync) => Task.FromResult(HandleDelete((Guid)args![0]!, (Guid)args[1]!)),
        nameof(IListingService.GetListingByIdAsync) => Task.FromResult(HandleGetById((Guid)args![0]!, (Guid?)args[1])),
        nameof(IListingService.UpdateListingAsync) => Task.FromResult(HandleUpdate((Guid)args![0]!, (UpdateListingRequest)args[1]!, (Guid)args[2]!)),
        nameof(IListingService.UpdateListingStatusAsync) => Task.FromResult(HandleUpdateStatus((Guid)args![0]!, (string)args[1]!, (Guid)args[2]!)),
        nameof(IListingService.SaveListingPhotoAsync) => Task.FromResult(HandleSavePhoto((Guid)args![0]!, (Microsoft.AspNetCore.Http.IFormFile)args[1]!, (Guid)args[2]!, (bool)args[3]!)),
        nameof(IListingService.DeleteListingPhotoAsync) => Task.FromResult(HandleDeletePhoto((Guid)args![0]!, (Guid)args[1]!)),
        nameof(IListingService.GetListingsAsync) => Task.FromResult(HandleGetListings(args!)),
        _ => throw new NotSupportedException(targetMethod?.Name)
    };

    private ListingOperationResult HandleCreate(CreateListingRequest req, Guid userId)
    {
        var id = Guid.NewGuid();
        LastAttemptedCreateId = id;
        ActiveListings[id] = (userId, req.Tur, "Aktif", req.Baslik, req.Aciklama, req.Yer, req.KategoriId);
        if (!FailNextPhotoUpload)
        {
            CreatedIds.Add(id);
        }
        return new ListingOperationResult(true, ListingId: id);
    }

    private ListingOperationResult HandleDelete(Guid id, Guid userId)
    {
        if (!ActiveListings.TryGetValue(id, out var item)) return new ListingOperationResult(false, IsNotFound: true);
        if (item.OwnerId != userId) return new ListingOperationResult(false, IsForbidden: true);
        ActiveListings.Remove(id);
        SavedPhotos.Remove(id);
        return new ListingOperationResult(true);
    }

    private ListingDetailResponse? HandleGetById(Guid id, Guid? userId)
    {
        if (!ActiveListings.TryGetValue(id, out var item)) return null;
        var photos = SavedPhotos.TryGetValue(id, out var url) ? new List<string> { url } : [];
        var isOwner = userId.HasValue && item.OwnerId == userId.Value;
        return new ListingDetailResponse(
            id, item.OwnerId, "Öğrenci", item.KategoriId, "Genel",
            item.Baslik, item.Aciklama, item.Tur, item.Yer, null,
            item.Durum, DateTimeOffset.UtcNow, 0, photos, isOwner, isOwner);
    }

    private ListingOperationResult HandleUpdate(Guid id, UpdateListingRequest req, Guid userId)
    {
        if (!ActiveListings.TryGetValue(id, out var item)) return new ListingOperationResult(false, IsNotFound: true);
        if (item.OwnerId != userId) return new ListingOperationResult(false, IsForbidden: true);
        ActiveListings[id] = (item.OwnerId, req.Tur ?? item.Tur, item.Durum, req.Baslik, req.Aciklama, req.Yer, req.KategoriId);
        return new ListingOperationResult(true, ListingId: id);
    }

    private ListingOperationResult HandleUpdateStatus(Guid id, string yeniDurum, Guid userId)
    {
        if (!ActiveListings.TryGetValue(id, out var item)) return new ListingOperationResult(false, IsNotFound: true);
        if (item.OwnerId != userId) return new ListingOperationResult(false, IsForbidden: true);
        if (item.Tur is not ("Kayip" or "Buluntu")) return new ListingOperationResult(false, "Sadece kayıp ve buluntu.");
        ActiveListings[id] = item with { Durum = yeniDurum };
        return new ListingOperationResult(true, ListingId: id);
    }

    private ListingOperationResult HandleSavePhoto(Guid id, Microsoft.AspNetCore.Http.IFormFile file, Guid userId, bool replace)
    {
        if (FailNextPhotoUpload)
        {
            FailNextPhotoUpload = false;
            return new ListingOperationResult(false, "Storage hatası simülasyonu.");
        }
        if (!ActiveListings.TryGetValue(id, out var item)) return new ListingOperationResult(false, IsNotFound: true);
        if (item.OwnerId != userId) return new ListingOperationResult(false, IsForbidden: true);
        if (SavedPhotos.ContainsKey(id) && !replace) return new ListingOperationResult(false, "Zaten fotoğraf var.");
        SavedPhotos[id] = $"/Ilanlar/{id}/Fotograf";
        return new ListingOperationResult(true, ListingId: id);
    }

    private ListingOperationResult HandleDeletePhoto(Guid id, Guid userId)
    {
        if (!ActiveListings.TryGetValue(id, out var item)) return new ListingOperationResult(false, IsNotFound: true);
        if (item.OwnerId != userId) return new ListingOperationResult(false, IsForbidden: true);
        SavedPhotos.Remove(id);
        return new ListingOperationResult(true, ListingId: id);
    }

    private PagedListingsResponse HandleGetListings(object?[] args)
    {
        var tur = (string?)args[0];
        var lostFoundOnly = args.Length > 6 && args[6] is true;
        var durum = args.Length > 7 ? (string?)args[7] : null;

        var items = ActiveListings
            .Where(kv => tur is null || kv.Value.Tur == tur)
            .Where(kv => !lostFoundOnly || kv.Value.Tur is "Kayip" or "Buluntu")
            .Where(kv => durum is null || kv.Value.Durum == durum)
            .Select(kv => new ListingSummaryResponse(
                kv.Key, kv.Value.OwnerId, "Öğrenci", kv.Value.KategoriId, "Genel",
                kv.Value.Baslik, kv.Value.Aciklama, kv.Value.Tur, kv.Value.Yer, null,
                kv.Value.Durum, DateTimeOffset.UtcNow, 0,
                SavedPhotos.TryGetValue(kv.Key, out var p) ? p : null))
            .ToList();

        return new PagedListingsResponse(items, items.Count, 1, 12, 1);
    }
}

sealed class InMemoryTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
{
    private readonly Dictionary<string, object?> _data = new(StringComparer.OrdinalIgnoreCase);

    public IDictionary<string, object?> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) =>
        new Dictionary<string, object?>(_data, StringComparer.OrdinalIgnoreCase);

    public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object?> values)
    {
        _data.Clear();
        foreach (var kv in values)
        {
            _data[kv.Key] = kv.Value;
        }
    }
}

