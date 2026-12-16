using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers.Api;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

internal static class ListingPhotoDatabaseChecks
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aR1sAAAAASUVORK5CYII=");

    public static async Task RunAsync(FixCampusDbContext db, string connection, Guid owner, Guid other, Guid lostCategory)
    {
        var storageTransport = new StorageTransport();
        using var storageHttp = new HttpClient(storageTransport);
        var storage = new SupabasePhotoStorage(storageHttp, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://test.example",
            ["Supabase:StorageSecretKey"] = "sb_secret_test-fixture"
        }).Build());

        var options = new DbContextOptionsBuilder<FixCampusDbContext>().UseNpgsql(connection).Options;
        async Task<Guid> CreateListing()
        {
            var listing = new Ilan
            {
                SahipId = owner, KategoriId = lostCategory, Tur = "Kayip",
                Baslik = "Fotoğraf testi", Aciklama = "Test", Yer = "Kampüs"
            };
            db.Ilanlar.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        }

        var id = await CreateListing();
        async Task<IActionResult> Upload(Guid user, byte[] image, string name = "../image.PNG", string mime = "image/png", int count = 1)
        {
            await using var requestDb = new FixCampusDbContext(options);
            using var stream = new MemoryStream(image);
            var file = new FormFile(stream, 0, image.Length, "dosya", name)
            {
                Headers = new HeaderDictionary(), ContentType = mime
            };
            var files = new FormFileCollection();
            for (var i = 0; i < count; i++) files.Add(file);
            var endpoint = PhotoController(requestDb, storage, user);
            endpoint.Request.Form = new FormCollection(new Dictionary<string, StringValues>(), files);
            return await endpoint.Upload(id, file, default);
        }

        Require(await Upload(other, Png) is ForbidResult, "Başkasının ilanına fotoğraf yüklendi.");
        Require(await Upload(owner, Png, mime: "text/html") is ObjectResult { StatusCode: 415 },
            "Yanlış MIME türü kabul edildi.");
        Require(await Upload(owner, new byte[100]) is ObjectResult { StatusCode: 415 },
            "Sahte PNG kabul edildi.");
        Require(await Upload(owner, Png, count: 2) is BadRequestObjectResult, "Birden fazla dosya kabul edildi.");
        Require(await Upload(owner, new byte[ListingPhotoFiles.MaxBytes + 1]) is ObjectResult { StatusCode: 413 },
            "5 MB üstü dosya kabul edildi.");
        Require(storageTransport.Objects.IsEmpty, "Geçersiz yükleme Storage'a ulaştı.");

        storageTransport.RejectNextUploadAfterWriting = true;
        Require(await Upload(owner, Png) is ObjectResult { StatusCode: 503 } && storageTransport.Objects.IsEmpty &&
            !await db.IlanFotograflari.AnyAsync(x => x.IlanId == id),
            "Storage hatasından sonra kısmi yükleme veya fotoğraf satırı kaldı.");

        var results = await Task.WhenAll(Upload(owner, Png), Upload(owner, Png));
        Require(results.Count(x => x is CreatedAtActionResult) == 1 && results.Count(x => x is ConflictObjectResult) == 1,
            "Eşzamanlı iki yükleme tek fotoğraf kuralını bozdu.");
        var photo = await db.IlanFotograflari.AsNoTracking().SingleAsync(x => x.IlanId == id);
        Require(photo.DosyaYolu == ListingPhotoFiles.Key(id, photo.Id, ".png") && storageTransport.Objects.Count == 1,
            "Storage anahtarı dosya adından bağımsız olmalı ve yalnızca bir nesne bulunmalı.");

        await using var readDb = new FixCampusDbContext(options);
        var detail = await new ListingsController(readDb).Get(id, default) as OkObjectResult;
        Require(detail?.Value is ListingResponse listing && listing.FotografUrl == ListingPhotoFiles.Url(id),
            "İlan API'si fotoğraf adresini döndürmedi.");
        var listingService = new ListingService(readDb, new ListingValidator(readDb),
            NullLogger<ListingService>.Instance, photoStorage: storage);
        var web = await listingService.GetListingByIdAsync(id, other, false);
        Require(web?.Fotograflar.Single() == $"/Ilanlar/{id}/Fotograf", "Web detayında ham Storage yolu gösterildi.");
        var read = PhotoController(readDb, storage, other);
        Require(await read.Get(id, default) is FileContentResult { ContentType: "image/png" } fileResult &&
            fileResult.FileContents.SequenceEqual(Png) && read.Response.Headers["X-Content-Type-Options"] == "nosniff",
            "Fotoğraf okunamadı veya güvenli Content-Type gönderilmedi.");
        Require(storageTransport.Objects.TryRemove(photo.DosyaYolu, out _) &&
            await read.Get(id, default) is NotFoundResult, "Supabase NoSuchKey yanıtı API 404 olarak dönmedi.");
        storageTransport.Objects[photo.DosyaYolu] = Png;

        await db.Ilanlar.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Durum, "Gizli"));
        Require(await read.Get(id, default) is NotFoundResult, "Gizli ilanın fotoğrafı görülebiliyor.");
        await db.Ilanlar.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Durum, "Aktif"));
        Require(await read.Delete(id, default) is ForbidResult, "Başkasının fotoğrafı silindi.");

        async Task<IActionResult> DeletePhoto()
        {
            await using var requestDb = new FixCampusDbContext(options);
            return await PhotoController(requestDb, storage, owner).Delete(id, default);
        }
        storageTransport.RejectDelete = true;
        Require(await DeletePhoto() is ObjectResult { StatusCode: 503 } &&
            await db.IlanFotograflari.AnyAsync(x => x.IlanId == id), "Başarısız silme sonrası fotoğraf kaydı kayboldu.");
        storageTransport.RejectDelete = false;
        Require(await DeletePhoto() is NoContentResult && await DeletePhoto() is NoContentResult &&
            storageTransport.Objects.IsEmpty && !await db.IlanFotograflari.AnyAsync(x => x.IlanId == id),
            "Fotoğraf silme işlemi veriyi ve nesneyi birlikte kaldırmadı.");

        Require(await Upload(owner, Png) is CreatedAtActionResult, "Fotoğraf tekrar yüklenemedi.");
        var listingApi = new ListingsController(readDb, photoStorage: storage) { ControllerContext = Context(owner) };
        readDb.ChangeTracker.Clear();
        Require(await listingApi.Delete(id, default) is NoContentResult && storageTransport.Objects.IsEmpty,
            "API üzerinden ilan silinirken Storage dosyası kalmış.");
        id = await CreateListing();
        Require(await Upload(owner, Png) is CreatedAtActionResult &&
            (await listingService.DeleteListingAsync(id, owner, false)).Success && storageTransport.Objects.IsEmpty,
            "Web üzerinden ilan silinirken Storage dosyası kalmış.");
        Console.WriteLine("PASS: PostgreSQL fotoğraf sahipliği, tür/boyut, eşzamanlı yükleme, gizlilik ve Storage temizliği.");
    }

    private static ListingPhotosController PhotoController(FixCampusDbContext db, SupabasePhotoStorage storage, Guid user) =>
        new(db, storage, TimeProvider.System, NullLogger<ListingPhotosController>.Instance) { ControllerContext = Context(user) };

    private static ControllerContext Context(Guid user) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], "Test"))
        }
    };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal sealed class StorageTransport : HttpMessageHandler
    {
        public ConcurrentDictionary<string, byte[]> Objects { get; } = new();
        public bool RejectNextUploadAfterWriting { get; set; }
        public bool RejectDelete { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Require(request.Headers.GetValues("apikey").Single() == "sb_secret_test-fixture" &&
                request.Headers.Authorization is null, "Storage gizli anahtar başlığı hatalı.");
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post)
            {
                const string prefix = "/storage/v1/object/ilan-fotograflari/";
                Require(path.StartsWith(prefix) && request.Content!.Headers.ContentType?.MediaType == "image/png",
                    "Supabase yükleme yolu veya türü yanlış.");
                Objects[path[prefix.Length..]] = await request.Content!.ReadAsByteArrayAsync(ct);
                if (RejectNextUploadAfterWriting)
                {
                    RejectNextUploadAfterWriting = false;
                    return new(HttpStatusCode.ServiceUnavailable);
                }
                return new(HttpStatusCode.OK);
            }
            if (request.Method == HttpMethod.Get)
            {
                const string prefix = "/storage/v1/object/authenticated/ilan-fotograflari/";
                Require(path.StartsWith(prefix), "Özel fotoğraf public Storage yolundan istenmiş.");
                return Objects.TryGetValue(path[prefix.Length..], out var image)
                    ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(image) }
                    : new(HttpStatusCode.BadRequest)
                    {
                        Content = JsonContent.Create(new { statusCode = "404", code = "NoSuchKey", error = "not_found" })
                    };
            }

            Require(request.Method == HttpMethod.Delete && path == "/storage/v1/object/ilan-fotograflari", "Storage silme yolu yanlış.");
            if (RejectDelete) return new(HttpStatusCode.ServiceUnavailable);
            using var data = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            Objects.TryRemove(data.RootElement.GetProperty("prefixes")[0].GetString()!, out _);
            return new(HttpStatusCode.OK);
        }
    }
}
