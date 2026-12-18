using System.Net;
using System.Text.Json;
using static System.Net.HttpStatusCode;
using static System.Net.Http.HttpMethod;

public sealed partial class LiveApiChecks
{
    public async Task CheckSwaggerAsync()
    {
        var status = await Send(Get, "/api/durum", OK);
        Require(status.GetProperty("status").GetString() == "ok", "API hazır değil.");
        await Send(Get, "/swagger/index.html", OK);
        var document = await Send(Get, "/openapi/v1.json", OK);
        var bearer = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Require(bearer.GetProperty("type").GetString() == "http" &&
            bearer.GetProperty("scheme").GetString() == "bearer" &&
            bearer.GetProperty("bearerFormat").GetString() == "JWT", "Swagger Bearer/JWT şeması eksik.");

        var paths = document.GetProperty("paths");
        var operations = new (string Path, string Method, int Status)[]
        {
            ("/api/ilanlar", "get", 200), ("/api/ilanlar", "post", 201),
            ("/api/ilanlar/benim", "get", 200), ("/api/ilanlar/sayfali", "get", 200),
            ("/api/ilanlar/{id}", "get", 200), ("/api/ilanlar/{id}", "put", 200), ("/api/ilanlar/{id}", "delete", 204),
            ("/api/ilanlar/{id}/katilim", "put", 200), ("/api/ilanlar/{id}/katilim", "delete", 200),
            ("/api/ilanlar/{id}/katilimcilar", "get", 200),
            ("/api/ilanlar/{id}/cozuldu", "put", 200), ("/api/ilanlar/{id}/aktif", "put", 200),
            ("/api/ilanlar/{id}/fotograf", "get", 200), ("/api/ilanlar/{id}/fotograf", "post", 201),
            ("/api/ilanlar/{id}/fotograf", "delete", 204),
            ("/api/sikayetler", "post", 204), ("/api/yonetim/sikayetler", "get", 200),
            ("/api/yonetim/sikayetler/{id}", "put", 200),
            ("/api/kategoriler", "get", 200), ("/api/kategoriler", "post", 201),
            ("/api/kategoriler/{id}", "put", 200), ("/api/kategoriler/{id}", "delete", 204),
            ("/api/profil", "get", 200), ("/api/profil", "put", 200), ("/api/auth/cikis", "post", 204),
            ("/api/yetki/ogrenci", "get", 200), ("/api/yetki/yonetici", "get", 200)
        };
        foreach (var (path, method, expected) in operations)
        {
            Require(paths.TryGetProperty(path, out var route) && route.TryGetProperty(method, out var op) &&
                op.TryGetProperty("security", out var security) && security.GetArrayLength() > 0 &&
                security.EnumerateArray().All(rule => rule.TryGetProperty("Bearer", out _)) &&
                op.GetProperty("responses").TryGetProperty(expected.ToString(), out _),
                $"Swagger: {method} {path} için Bearer veya {expected} yanıtı eksik.");
        }
        foreach (var (path, method) in new[] { ("/api/durum", "get"), ("/api/auth/giris", "post"),
            ("/api/auth/kayit", "post"), ("/api/auth/yenile", "post"), ("/api/ornek/ilanlar", "get") })
        {
            var op = paths.GetProperty(path).GetProperty(method);
            Require(!op.TryGetProperty("security", out var security) || security.GetArrayLength() == 0,
                $"Swagger: {method} {path} herkese açık olmalı.");
        }
        Require(paths.GetProperty("/api/ilanlar/{id}/fotograf").GetProperty("post").GetProperty("requestBody")
            .GetProperty("content").TryGetProperty("multipart/form-data", out _), "Swagger fotoğraf formu eksik.");
        Console.WriteLine($"PASS: Swagger, {operations.Length} korumalı işlem, 5 açık işlem ve fotoğraf formu.");
    }

    private async Task CheckProfileAsync(string owner, string other)
    {
        const string path = "/api/profil";
        var original = await Send(Get, path, OK, owner);
        var otherProfile = await Send(Get, path, OK, other);
        var name = original.GetProperty("adSoyad").GetString()!;
        Require(name.Length is >= 2 and <= 100 && name.Trim() == name,
            "Profil adı API üzerinden aynen geri yüklenemiyor. Farklı bir test hesabı seçin.");
        var temporary = $"API Test {Guid.NewGuid():N}";
        var body = new { adSoyad = $" {temporary} ", id = otherProfile.GetProperty("id").GetGuid(), rol = "Yonetici" };
        await Send(Put, path, Unauthorized, body: body);
        await Send(Put, path, BadRequest, owner, new { adSoyad = "  " });
        try
        {
            var updated = await Send(Put, path, OK, owner, body);
            var saved = await Send(Get, path, OK, owner);
            Require(updated.GetProperty("adSoyad").GetString() == temporary &&
                saved.GetProperty("adSoyad").GetString() == temporary, "Profil adı kaydedilmedi.");
            foreach (var key in new[] { "id", "rol", "bolum", "sinif", "olusturulmaTarihi" })
                Require(JsonElement.DeepEquals(original.GetProperty(key), saved.GetProperty(key)),
                    $"Profil güncellemesinde {key} değişti.");
            Require(JsonElement.DeepEquals(otherProfile, await Send(Get, path, OK, other)),
                "İkinci öğrencinin profili değişti.");
        }
        finally
        {
            // Başka bir oturum aynı anda düzenlediyse o değişikliği ezme.
            var current = await Send(Get, path, OK, owner);
            if (current.GetProperty("adSoyad").GetString() == temporary)
            {
                await Send(Put, path, OK, owner, new { adSoyad = name });
                current = await Send(Get, path, OK, owner);
            }
            Require(JsonElement.DeepEquals(original, current), "İlk test hesabının profilini kontrol edin.");
        }
        Console.WriteLine("PASS: profil güncelleme, hesap ayrımı, rol koruması ve eski ada dönüş.");
    }

    private async Task CheckPagesAsync(string student, string prefix, Guid lostId, string category)
    {
        const string path = "/api/ilanlar/sayfali";
        var search = $"{path}?q={Uri.EscapeDataString(prefix)}";
        await Send(Get, path, Unauthorized);
        var seen = new HashSet<Guid>();
        for (var page = 1; page <= createdIds.Count; page++)
        {
            var result = await Send(Get, $"{search}&sayfa={page}&sayfaBoyutu=1", OK, student);
            var items = result.GetProperty("items");
            Require(result.GetProperty("page").GetInt32() == page && result.GetProperty("pageSize").GetInt32() == 1 &&
                result.GetProperty("totalCount").GetInt32() == createdIds.Count &&
                result.GetProperty("totalPages").GetInt32() == createdIds.Count && items.GetArrayLength() == 1 &&
                seen.Add(items[0].GetProperty("id").GetGuid()), $"Sayfa {page} hatalı veya önceki ilanı tekrarlıyor.");
        }
        Require(seen.SetEquals(createdIds), "Arama sonuçlarında eksik veya ilgisiz ilan var.");
        var filtered = await Send(Get, $"{search}&kategoriId={category}", OK, student);
        Require(filtered.GetProperty("totalCount").GetInt32() == 1 &&
            filtered.GetProperty("items").GetArrayLength() == 1 && ContainsId(filtered.GetProperty("items"), lostId),
            "Kategori ve arama birlikte doğru ilanı döndürmedi.");
        var empty = await Send(Get, $"{search}-yok&kategoriId={category}", OK, student);
        Require(empty.GetProperty("totalCount").GetInt32() == 0 && empty.GetProperty("items").GetArrayLength() == 0,
            "Kategori filtresi arama metnini yok saydı.");
        Console.WriteLine("PASS: metin arama, kategori filtresi, sayfa toplamları ve tekrar etmeyen kayıtlar.");
    }

    private async Task CheckStatusAsync(string path, string owner, string other)
    {
        foreach (var (action, status) in new[] { ("cozuldu", "Cozuldu"), ("aktif", "Aktif") })
        {
            var target = $"{path}/{action}";
            await Send(Put, target, Unauthorized);
            await Send(Put, target, Forbidden, other);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var result = await Send(Put, target, OK, owner);
                Require(result.GetProperty("durum").GetString() == status, $"Beklenen durum: {status}.");
            }
            var detail = await Send(Get, path, OK, other);
            Require(detail.GetProperty("durum").GetString() == status, $"{status} kalıcı değil.");
        }
        Console.WriteLine("PASS: çözüldü, yeniden aktif, tekrarlanan istek ve sahiplik.");
    }

    private async Task CheckPhotoAsync(string path, string owner, string other)
    {
        var photo = path + "/fotograf";
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aR1sAAAAASUVORK5CYII=");
        MultipartFormDataContent Form(string mime = "image/png")
        {
            var file = new ByteArrayContent(png);
            file.Headers.ContentType = new(mime);
            return new MultipartFormDataContent { { file, "dosya", "test.png" } };
        }

        await Send(Get, photo, Unauthorized);
        await Send(Get, photo, NotFound, owner);
        await Send(Post, photo, Unauthorized, body: Form());
        await Send(Post, photo, Forbidden, other, Form());
        await Send(Post, photo, UnsupportedMediaType, owner, Form("text/plain"));
        var upload = await Send(Post, photo, Created, owner, Form());
        var detail = await Send(Get, path, OK, other);
        Require(upload.GetProperty("fotografUrl").GetString() == photo &&
            detail.GetProperty("fotografUrl").GetString() == photo, "Fotoğraf URL bilgisi yanlış.");
        await Send(Post, photo, Conflict, owner, Form());
        await Send(Delete, photo, Unauthorized);
        await Send(Delete, photo, Forbidden, other);
        await Send(Get, photo, OK, other, expectedPhoto: png);
        await Send(Delete, photo, NoContent, owner);
        await Send(Get, photo, NotFound, other);
        Console.WriteLine("PASS: fotoğraf yükleme, içerik, sahiplik, tekrar engeli ve silme.");
    }

    private async Task CheckComplaintAsync(Guid id, string owner, string other, string? admin)
    {
        const string reports = "/api/sikayetler";
        const string queue = "/api/yonetim/sikayetler";
        var body = new { ilanId = id, neden = $"Geçici API kontrolü {id}" };
        await Send(Post, reports, Unauthorized, body: body);
        await Send(Post, reports, Forbidden, owner, body);
        await Send(Post, reports, BadRequest, other, new { ilanId = id, neden = " " });
        await Send(Post, reports, NoContent, other, body);
        await Send(Post, reports, Conflict, other, body);
        await Send(Get, queue, Unauthorized);
        await Send(Get, queue, Forbidden, other);
        Console.WriteLine("PASS: şikâyet gönderimi, geçersiz neden, kendi ilanı ve tekrar engeli.");
        if (admin is null) return;

        await Send(Get, queue + "?durum=Gecersiz", BadRequest, admin);
        var pending = await Send(Get, queue, OK, admin);
        var report = pending.EnumerateArray().Single(row => row.GetProperty("ilanId").GetGuid() == id &&
            row.GetProperty("neden").GetString() == body.neden && row.GetProperty("durum").GetString() == "Bekliyor");
        var reportId = report.GetProperty("id").GetGuid();
        var target = $"{queue}/{reportId}";
        // Gizli ilanı sahibi silemez. Test kaydını görünür bırakarak incelemeyi kapat.
        var review = new { gizle = false };
        await Send(Put, target, Unauthorized, body: review);
        await Send(Put, target, Forbidden, other, review);
        var result = await Send(Put, target, OK, admin, review);
        Require(result.GetProperty("durum").GetString() == "Incelendi" &&
            result.GetProperty("ilanDurum").GetString() == "Aktif", "Şikâyet incelemesi hatalı.");
        await Send(Put, target, Conflict, admin, review);
        Require(!ContainsId(await Send(Get, queue, OK, admin), reportId) &&
            ContainsId(await Send(Get, queue + "?durum=Incelendi", OK, admin), reportId),
            "Şikâyet doğru yönetim listesine taşınmadı.");
        Console.WriteLine("PASS: yönetici incelemesi, bekleyen ve incelenen listeleri, tekrar engeli.");
    }

    private async Task CheckCategoriesAsync(string student, string admin)
    {
        const string categories = "/api/kategoriler";
        var initial = new { ad = $"Test {Guid.NewGuid():N}", tur = "Kayip" };
        var update = new { ad = initial.ad + " yeni", tur = "Buluntu" };
        await Send(Post, categories, Unauthorized, body: initial);
        await Send(Post, categories, Forbidden, student, initial);
        await Send(Post, categories, BadRequest, admin, new { ad = " ", tur = "Kayip" });
        var created = await Send(Post, categories, Created, admin, initial);
        var id = created.GetProperty("id").GetGuid();
        categoryId = id;
        var target = $"{categories}/{id}";
        await Send(Post, categories, Conflict, admin, initial);
        Require(ContainsId(await Send(Get, categories + "?tur=Kayip", OK, student), id), "Yeni kategori görünmüyor.");
        await Send(Put, target, Unauthorized, body: update);
        await Send(Put, target, Forbidden, student, update);
        await Send(Put, target, OK, admin, update);
        await Send(Delete, target, Unauthorized);
        await Send(Delete, target, Forbidden, student);
        var list = await Send(Get, categories + "?tur=Buluntu", OK, student);
        Require(list.EnumerateArray().Any(row => row.GetProperty("id").GetGuid() == id &&
            row.GetProperty("ad").GetString() == update.ad && row.GetProperty("tur").GetString() == update.tur),
            "Kategori güncellemesi kalıcı değil.");
        await Send(Delete, target, NoContent, admin);
        categoryId = null;
        Require(!ContainsId(await Send(Get, categories, OK, student), id), "Silinen kategori hâlâ listede.");
        Console.WriteLine("PASS: yönetici kategori CRUD, öğrenci erişimi, doğrulama ve tekrar engeli.");
    }
}
