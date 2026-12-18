using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

public sealed partial class LiveApiChecks(HttpClient http)
{
    private int checks;
    private readonly List<string> sessions = [];
    private readonly HashSet<Guid> createdIds = [];
    private Guid? categoryId;

    private async Task<JsonElement> Send(HttpMethod method, string path, HttpStatusCode expected,
        string? token = null, object? body = null, byte[]? expectedPhoto = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        if (body is not null) request.Content = body as HttpContent ?? JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        if (response.StatusCode != expected)
            throw new InvalidOperationException($"{method} {path}: beklenen {(int)expected}, gelen {(int)response.StatusCode}.");
        checks++;
        var media = response.Content.Headers.ContentType?.MediaType;
        if (expectedPhoto is not null)
        {
            Require(media == "image/png" && (await response.Content.ReadAsByteArrayAsync()).SequenceEqual(expectedPhoto),
                "İndirilen fotoğrafın türü veya içeriği hatalı.");
        }
        else if (media?.Contains("json") == true)
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        return default;
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private async Task<(string Token, Guid Id)> Login((string Email, string Password) account, string role)
    {
        var login = await Send(HttpMethod.Post, "/api/auth/giris", HttpStatusCode.OK,
            body: new { account.Email, account.Password });
        var token = login.GetProperty("access_token").GetString()!;
        sessions.Add(token);
        var profile = await Send(HttpMethod.Get, "/api/profil", HttpStatusCode.OK, token);
        Require(profile.GetProperty("rol").GetString() == role, $"Beklenen test hesabı rolü: {role}.");
        return (token, profile.GetProperty("id").GetGuid());
    }

    public async Task RunAsync(Func<string, (string Email, string Password)> account, bool full)
    {
        string? owner = null, admin = null;
        var cleanupFailed = false;
        try
        {
            var first = await Login(account("1. öğrenci"), "Ogrenci");
            owner = first.Token;
            var second = await Login(account("2. öğrenci"), "Ogrenci");
            Require(first.Id != second.Id, "İki farklı öğrenci hesabı girilmelidir.");
            if (full)
            {
                var manager = await Login(account("Yönetici"), "Yonetici");
                Require(manager.Id != first.Id && manager.Id != second.Id, "Yönetici hesabı farklı olmalıdır.");
                admin = manager.Token;
                await Send(HttpMethod.Get, "/api/yetki/yonetici", HttpStatusCode.OK, admin);
            }
            await Send(HttpMethod.Get, "/api/yetki/ogrenci", HttpStatusCode.OK, owner);
            await Send(HttpMethod.Get, "/api/yetki/yonetici", HttpStatusCode.Forbidden, owner);
            await CheckProfileAsync(owner, second.Token);
            await CheckListingsAsync(owner, second.Token, first.Id, second.Id, admin);
        }
        finally
        {
            async Task Cleanup(HttpMethod method, string path, string token)
            {
                try { await Send(method, path, HttpStatusCode.NoContent, token); }
                catch
                {
                    Console.Error.WriteLine($"Temizlik başarısız: {method} {path}");
                    cleanupFailed = true;
                }
            }
            foreach (var id in createdIds)
                await Cleanup(HttpMethod.Delete, $"/api/ilanlar/{id}", owner!);
            if (categoryId is not null)
                await Cleanup(HttpMethod.Delete, $"/api/kategoriler/{categoryId}", admin!);
            foreach (var token in sessions)
                await Cleanup(HttpMethod.Post, "/api/auth/cikis", token);
            sessions.Clear();
        }
        Require(!cleanupFailed, "Test verileri veya oturumlar tamamen temizlenemedi.");
        Console.WriteLine($"PASS: {checks} HTTP isteği, test verilerinin temizliği ve oturumların kapatılması.");
    }

    private static bool ContainsId(JsonElement rows, Guid id) =>
        rows.EnumerateArray().Any(row => row.GetProperty("id").GetGuid() == id);

    private async Task CheckListingsAsync(string firstToken, string secondToken, Guid ownerId, Guid reporterId, string? admin)
    {
        var categories = await Send(HttpMethod.Get, "/api/kategoriler", HttpStatusCode.OK, firstToken);
        var categoryIds = categories.EnumerateArray().GroupBy(x => x.GetProperty("tur").GetString()!)
            .ToDictionary(x => x.Key, x => x.First().GetProperty("id").GetString()!);
        foreach (var type in new[] { "Sosyal", "Kayip", "Buluntu" })
            Require(categoryIds.ContainsKey(type), $"{type} kategorisi eksik. docs/hafta-03-kategoriler.sql veya " +
                "docs/hafta-09-ornek-veri.sql içindeki kategori bölümünü kontrol edin.");
        await Send(HttpMethod.Get, "/api/ilanlar", HttpStatusCode.Unauthorized);
        await Send(HttpMethod.Get, "/api/kategoriler", HttpStatusCode.Unauthorized);
        var prefix = "[CRUD TEST " + Guid.NewGuid().ToString("N") + "]";
        var listings = new Dictionary<string, Guid>();
        Dictionary<string, object?> Body(string type) => new()
        {
            ["baslik"] = " " + prefix + " " + type + " ", ["aciklama"] = " Geçici canlı API testi ",
            ["yer"] = " Kampüs ", ["kategoriId"] = categoryIds[type], ["tur"] = type,
            ["bulusmaTarihi"] = type == "Sosyal" ? DateTimeOffset.UtcNow.AddDays(1) : null,
            // DTO bu alanları kabul etmemeli; sahip ve durum sunucudan gelmeli.
            ["sahipId"] = reporterId, ["durum"] = "Gizli"
        };
        foreach (var type in new[] { "Sosyal", "Kayip", "Buluntu" })
        {
            var body = Body(type);
            var created = await Send(HttpMethod.Post, "/api/ilanlar", HttpStatusCode.Created, firstToken, body);
            var id = created.GetProperty("id").GetGuid();
            createdIds.Add(id);
            listings.Add(type, id);
            Require(created.GetProperty("sahipId").GetGuid() == ownerId &&
                created.GetProperty("durum").GetString() == "Aktif", "Sahip/durum sunucudan alınmadı.");
            Require(created.GetProperty("baslik").GetString() == body["baslik"]!.ToString()!.Trim(), "Başlık trim uygulanmadı.");
            var path = "/api/ilanlar/" + id;
            await Send(HttpMethod.Get, path, HttpStatusCode.OK, firstToken);
            var list = await Send(HttpMethod.Get, "/api/ilanlar", HttpStatusCode.OK, firstToken);
            Require(ContainsId(list, id), "İlan listede bulunamadı.");
            var mine = "/api/ilanlar/benim?tur=" + type.ToLowerInvariant();
            var ownList = await Send(HttpMethod.Get, mine, HttpStatusCode.OK, firstToken);
            var otherList = await Send(HttpMethod.Get, mine, HttpStatusCode.OK, secondToken);
            Require(ContainsId(ownList, id) && !ContainsId(otherList, id), "İlanlarım hesabı veya türü ayıramadı.");
            body["baslik"] = prefix + " güncellendi";
            await Send(HttpMethod.Put, path, HttpStatusCode.Forbidden, secondToken, body);
            await Send(HttpMethod.Delete, path, HttpStatusCode.Forbidden, secondToken);
            var updated = await Send(HttpMethod.Put, path, HttpStatusCode.OK, firstToken, body);
            Require(updated.GetProperty("baslik").GetString() == body["baslik"]!.ToString(), "Güncelleme hatalı.");
            var readBack = await Send(HttpMethod.Get, path, HttpStatusCode.OK, firstToken);
            Require(readBack.GetProperty("baslik").GetString() == body["baslik"]!.ToString(), "Güncelleme kalıcı değil.");
            if (type == "Sosyal")
            {
                await Send(HttpMethod.Put, path + "/cozuldu", HttpStatusCode.Conflict, firstToken);
                await Send(HttpMethod.Put, path + "/aktif", HttpStatusCode.Conflict, firstToken);
                await CheckParticipationAsync(path, firstToken, secondToken);
            }
            else
            {
                await CheckStatusAsync(path, firstToken, secondToken);
                if (admin is not null) await CheckPhotoAsync(path, firstToken, secondToken);
                if (type == "Kayip") await CheckComplaintAsync(id, firstToken, secondToken, admin);
                await Send(HttpMethod.Put, path + "/katilim", HttpStatusCode.Conflict, secondToken);
                await Send(HttpMethod.Get, path + "/katilimcilar", HttpStatusCode.NotFound, firstToken);
            }
        }
        await CheckPagesAsync(secondToken, prefix, listings["Kayip"], categoryIds["Kayip"]);
        foreach (var (type, id) in listings)
        {
            var path = "/api/ilanlar/" + id;
            await Send(HttpMethod.Delete, path, HttpStatusCode.NoContent, firstToken);
            createdIds.Remove(id);
            await Send(HttpMethod.Get, path, HttpStatusCode.NotFound, firstToken);
            Console.WriteLine($"PASS: {type} — CRUD, kalıcılık ve ikinci hesap için 403.");
        }
        if (admin is not null) await CheckCategoriesAsync(firstToken, admin);
        var invalid = Body("Kayip"); invalid["kategoriId"] = Guid.NewGuid();
        await Send(HttpMethod.Post, "/api/ilanlar", HttpStatusCode.BadRequest, firstToken, invalid);
        invalid = Body("Kayip"); invalid["kategoriId"] = categoryIds["Sosyal"];
        await Send(HttpMethod.Post, "/api/ilanlar", HttpStatusCode.BadRequest, firstToken, invalid);
        invalid = Body("Sosyal"); invalid["bulusmaTarihi"] = null;
        await Send(HttpMethod.Post, "/api/ilanlar", HttpStatusCode.BadRequest, firstToken, invalid);
        invalid = Body("Kayip"); invalid["baslik"] = " ";
        await Send(HttpMethod.Post, "/api/ilanlar", HttpStatusCode.BadRequest, firstToken, invalid);
        var missing = "/api/ilanlar/" + Guid.NewGuid();
        await Send(HttpMethod.Get, missing, HttpStatusCode.NotFound, firstToken);
        await Send(HttpMethod.Put, missing, HttpStatusCode.NotFound, firstToken, Body("Kayip"));
        await Send(HttpMethod.Delete, missing, HttpStatusCode.NotFound, firstToken);
        await Send(HttpMethod.Get, missing + "/katilimcilar", HttpStatusCode.NotFound, firstToken);
    }

    private async Task CheckParticipationAsync(string path, string firstToken, string secondToken)
    {
        var participation = path + "/katilim";
        var participantPath = path + "/katilimcilar";
        await Send(HttpMethod.Get, participantPath, HttpStatusCode.Unauthorized);
        await Send(HttpMethod.Get, participantPath, HttpStatusCode.Forbidden, secondToken);
        var initiallyEmpty = await Send(HttpMethod.Get, participantPath, HttpStatusCode.OK, firstToken);
        Require(initiallyEmpty.GetArrayLength() == 0, "Yeni buluşmanın katılımcı listesi boş olmalıdır.");
        await Send(HttpMethod.Put, participation, HttpStatusCode.Unauthorized);
        for (var attempt = 0; attempt < 2; attempt++)
            RequireParticipation(await Send(HttpMethod.Put, participation, HttpStatusCode.OK, secondToken), 1, true);

        var participantProfile = await Send(HttpMethod.Get, "/api/profil", HttpStatusCode.OK, secondToken);
        var participants = await Send(HttpMethod.Get, participantPath, HttpStatusCode.OK, firstToken);
        Require(participants.GetArrayLength() == 1 &&
            participants[0].GetProperty("adSoyad").GetString() == participantProfile.GetProperty("adSoyad").GetString(),
            "Katılan ikinci hesabın adı listede bulunmalıdır.");
        foreach (var field in new[] { "bolum", "sinif" })
            Require(participants[0].GetProperty(field).ToString() == participantProfile.GetProperty(field).ToString(),
                "Katılımcının akademik bilgileri profil ile aynı olmalıdır.");
        Require(participants[0].EnumerateObject().Select(field => field.Name).ToHashSet()
            .SetEquals(new[] { "adSoyad", "bolum", "sinif" }),
            "Katılımcı listesi yalnızca ad ve akademik bilgileri içermelidir.");
        await Send(HttpMethod.Get, participantPath, HttpStatusCode.Forbidden, secondToken);
        RequireParticipation(await Send(HttpMethod.Get, path, HttpStatusCode.OK, firstToken), 1, false);
        RequireParticipation(await Send(HttpMethod.Delete, participation, HttpStatusCode.OK, firstToken), 1, false);
        for (var attempt = 0; attempt < 2; attempt++)
            RequireParticipation(await Send(HttpMethod.Delete, participation, HttpStatusCode.OK, secondToken), 0, false);
        RequireParticipation(await Send(HttpMethod.Get, path, HttpStatusCode.OK, secondToken), 0, false);
        var afterLeaving = await Send(HttpMethod.Get, participantPath, HttpStatusCode.OK, firstToken);
        Require(afterLeaving.GetArrayLength() == 0, "Katılım geri alınınca katılımcı listesi boşalmalıdır.");
        Console.WriteLine("PASS: katılma, hesap ayrımı, sahip için katılımcı listesi, 401/403 ve geri alma.");
    }

    private static void RequireParticipation(JsonElement listing, int count, bool attending)
    {
        Require(listing.GetProperty("katilimciSayisi").GetInt32() == count &&
            listing.GetProperty("katiliyor").GetBoolean() == attending,
            "Katılım sayısı veya kullanıcının katılım durumu yanlış.");
    }
}
