using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers.Api;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

internal static class ModerationDatabaseChecks
{
    public static async Task RunAsync(
        FixCampusDbContext db,
        string connectionString,
        Guid ownerId,
        Guid reporterId,
        ListingsController ownerListings)
    {
        var categories = new CategoriesController(db);
        var moderation = new ModerationController(db);

        // 0. Geçersiz tür filtreleri 400 dönmeli, farklı harf büyüklüğündeki geçerli tür kabul edilmeli
        Require(await categories.List("Gecersiz", default) is BadRequestObjectResult &&
            await ownerListings.List(tur: "Gecersiz", ct: default) is BadRequestObjectResult &&
            await ownerListings.PagedList(tur: "Gecersiz", ct: default) is BadRequestObjectResult &&
            await ownerListings.MyListings("Gecersiz", default) is BadRequestObjectResult,
            "Geçersiz tür filtresi 400 BadRequest dönmedi.");
        Require(await categories.List("sosyal", default) is OkObjectResult,
            "Küçük harfli geçerli tür filtresi 200 dönmedi.");

        // 1. Kategori CRUD, Türkçe büyük/küçük harf duyarsız tekrar engeli ve kullanılan kategori kuralları
        var created = await categories.Create(new SaveCategoryRequest { Ad = "  İletişim Kulübü  ", Tur = "Sosyal" }, default);
        if (created is not ObjectResult { StatusCode: 201, Value: CategoryResponse createdCat } ||
            createdCat.Ad != "İletişim Kulübü" || createdCat.Tur != "Sosyal")
            throw new Exception("Yönetici yeni kategori ekleyemedi.");

        Require(await categories.Create(new SaveCategoryRequest { Ad = "iletişim kulübü", Tur = "Sosyal" }, default) is ConflictObjectResult,
            "Aynı türde farklı harf büyüklüğündeki yinelenen kategori 409 dönmedi.");

        var sameNameDifferentType = await categories.Create(new SaveCategoryRequest { Ad = "İletişim Kulübü", Tur = "Kayip" }, default);
        if (sameNameDifferentType is not ObjectResult { StatusCode: 201, Value: CategoryResponse lostCat })
            throw new Exception("Farklı türde aynı adlı kategori eklenemedi.");

        Require(await categories.Update(Guid.NewGuid(), new SaveCategoryRequest { Ad = "Yok", Tur = "Sosyal" }, default) is NotFoundObjectResult,
            "Bulunmayan kategori güncellemesi 404 dönmedi.");

        var secondSocial = (CategoryResponse)((ObjectResult)await categories.Create(
            new SaveCategoryRequest { Ad = "Müzik", Tur = "Sosyal" }, default)).Value!;
        Require(await categories.Update(secondSocial.Id, new SaveCategoryRequest { Ad = "İLETİŞİM KULÜBÜ", Tur = "Sosyal" }, default) is ConflictObjectResult,
            "Güncellemede büyük/küçük harf duyarsız yinelenen kategori 409 dönmedi.");

        // Kullanılmayan kategorinin türü değiştirilebilir ve silinebilir.
        var moved = await categories.Update(secondSocial.Id, new SaveCategoryRequest { Ad = "Müzik Aleti", Tur = "Buluntu" }, default);
        Require(moved is OkObjectResult { Value: CategoryResponse movedCat } && movedCat.Ad == "Müzik Aleti" && movedCat.Tur == "Buluntu",
            "Kullanılmayan kategorinin adı ve türü güncellenemedi.");
        Require(await categories.Delete(secondSocial.Id, default) is NoContentResult,
            "Kullanılmayan kategori silinemedi.");
        Require(await categories.Delete(Guid.NewGuid(), default) is NotFoundObjectResult,
            "Bulunmayan kategori silme 404 dönmedi.");

        // Kullanılan kategoride ad değişebilir; tür değiştirme ve silme 409 döner.
        var linkedListing = new Ilan
        {
            SahipId = ownerId,
            KategoriId = lostCat.Id,
            Tur = "Kayip",
            Baslik = "Şikâyet testi kayıp kart",
            Aciklama = "Yönetim API deneme ilanı",
            Yer = "Kampüs",
            Durum = "Aktif"
        };
        var hideListing = new Ilan
        {
            SahipId = ownerId,
            KategoriId = lostCat.Id,
            Tur = "Kayip",
            Baslik = "Gizlenecek uygunsuz ilan",
            Aciklama = "Gizleme testi",
            Yer = "Kampüs",
            Durum = "Aktif"
        };
        db.Ilanlar.AddRange(linkedListing, hideListing);
        await db.SaveChangesAsync();

        Require(await categories.Update(lostCat.Id, new SaveCategoryRequest { Ad = "İletişim", Tur = "Buluntu" }, default) is ConflictObjectResult,
            "İlanı bulunan kategorinin türü değiştirilebildi.");
        Require(await categories.Delete(lostCat.Id, default) is ConflictObjectResult,
            "İlanı bulunan kategori silinebildi.");
        var renamed = await categories.Update(lostCat.Id, new SaveCategoryRequest { Ad = "İletişim & Kartlar", Tur = "Kayip" }, default);
        Require(renamed is OkObjectResult { Value: CategoryResponse renamedCat } && renamedCat.Ad == "İletişim & Kartlar",
            "İlanı bulunan kategorinin adı aynı türde güncellenemedi.");

        // 2. Şikâyet listeleme, incelemeyi kapatma, eşzamanlı kapatma (409) ve ilanı gizleme
        var keepComplaint = new Sikayet { IlanId = linkedListing.Id, BildirenId = reporterId, Neden = "Kontrol edilecek kayıt" };
        var hideComplaint = new Sikayet { IlanId = hideListing.Id, BildirenId = reporterId, Neden = "Uygunsuz içerik" };
        db.Sikayetler.AddRange(keepComplaint, hideComplaint);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Require(await moderation.ListComplaints("Gecersiz", default) is BadRequestObjectResult,
            "Geçersiz şikâyet durum filtresi 400 dönmedi.");
        var pending = await moderation.ListComplaints("Bekliyor", default);
        Require(pending is OkObjectResult { Value: List<AdminComplaintResponse> pendingList } &&
            pendingList.Any(x => x.Id == keepComplaint.Id && x.IlanBaslik == linkedListing.Baslik) &&
            pendingList.Any(x => x.Id == hideComplaint.Id && x.IlanBaslik == hideListing.Baslik),
            "Bekleyen şikâyetler yönetim API'sinden dönmedi.");

        Require(await moderation.ReviewComplaint(Guid.NewGuid(), new ReviewComplaintRequest { Gizle = false }, default) is NotFoundObjectResult,
            "Bulunmayan şikâyet 404 dönmedi.");

        // Eşzamanlı inceleme (gizle: false): iki ayrı DbContext aynı Bekliyor kaydını okur, ikincisi 409 almalıdır.
        await using (var otherDb = new FixCampusDbContext(new DbContextOptionsBuilder<FixCampusDbContext>().UseNpgsql(connectionString).Options))
        {
            var trackedBySecond = await otherDb.Sikayetler.Include(x => x.Ilan).SingleAsync(x => x.Id == keepComplaint.Id);
            var closed = await moderation.ReviewComplaint(keepComplaint.Id, new ReviewComplaintRequest { Gizle = false }, default);
            Require(closed is OkObjectResult { Value: AdminComplaintResponse closedItem } &&
                closedItem.Durum == "Incelendi" && closedItem.IlanDurum == "Aktif",
                "Şikâyet incelemesi kapatılamadı veya ilan yanlışlıkla gizlendi.");

            trackedBySecond.Durum = "Incelendi";
            var concurrencyCaught = false;
            try
            {
                await otherDb.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                concurrencyCaught = true;
            }
            Require(concurrencyCaught, "Eşzamanlı şikâyet kapatmada DbUpdateConcurrencyException oluşmadı.");
        }

        Require(await moderation.ReviewComplaint(keepComplaint.Id, new ReviewComplaintRequest { Gizle = true }, default) is ConflictObjectResult,
            "Daha önce incelenmiş şikâyet tekrar işlenebildi.");

        // İlanı gizle (gizle: true) -> şikâyet Incelendi, ilan Gizli ve ortak/sahip API akışlarından kaybolur.
        var hidden = await moderation.ReviewComplaint(hideComplaint.Id, new ReviewComplaintRequest { Gizle = true }, default);
        Require(hidden is OkObjectResult { Value: AdminComplaintResponse hiddenItem } &&
            hiddenItem.Durum == "Incelendi" && hiddenItem.IlanDurum == "Gizli",
            "İlan gizleme işlemi beklenen yanıtı dönmedi.");

        var reviewed = await moderation.ListComplaints("incelendi", default);
        Require(reviewed is OkObjectResult { Value: List<AdminComplaintResponse> reviewedList } &&
            reviewedList.Any(x => x.Id == keepComplaint.Id && x.IlanDurum == "Aktif") &&
            reviewedList.Any(x => x.Id == hideComplaint.Id && x.IlanDurum == "Gizli"),
            "İncelenen şikâyetler listesinde güncel durumlar görünmedi.");

        Require(await ownerListings.Get(hideListing.Id, default) is NotFoundObjectResult,
            "Gizlenen ilan detay ucundan erişilebilir kaldı.");
        var visibleList = (List<ListingResponse>)((OkObjectResult)await ownerListings.List(default)).Value!;
        Require(visibleList.All(x => x.Id != hideListing.Id) && visibleList.Any(x => x.Id == linkedListing.Id),
            "Gizlenen ilan ortak listeden kalkmadı veya korunan ilan kayboldu.");
        var myListings = (List<ListingResponse>)((OkObjectResult)await ownerListings.MyListings(default)).Value!;
        Require(myListings.All(x => x.Id != hideListing.Id),
            "Gizlenen ilan İlanlarım ucunda görünmeye devam etti.");

        // Temizlik: testte açılan kayıtları kaldır (diğer testleri etkilemesin).
        db.ChangeTracker.Clear();
        db.Ilanlar.RemoveRange(await db.Ilanlar.Where(x => x.Id == linkedListing.Id || x.Id == hideListing.Id).ToListAsync());
        await db.SaveChangesAsync();
        db.Kategoriler.RemoveRange(await db.Kategoriler.Where(x => x.Id == createdCat.Id || x.Id == lostCat.Id).ToListAsync());
        await db.SaveChangesAsync();

        Console.WriteLine("PASS: PostgreSQL yönetim API kategori CRUD, Türkçe tekrar engeli, kullanılan kategori kuralları, şikâyet inceleme, eşzamanlı 409 ve ilan gizleme.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
