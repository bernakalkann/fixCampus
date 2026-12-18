using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using FixCampus.Web.Authorization;
using FixCampus.Web.Auth;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Networking;
using FixCampus.Web.OpenApi;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

internal static class ListingReportWebDatabaseChecks
{
    private const string AuthCookie = "FixCampus.ReportTests";

    public static async Task RunAsync(FixCampusDbContext db, string connection, Guid owner, Guid reporter, Guid categoryId)
    {
        var listing = NewListing(owner, categoryId, "Bildirim testi <ilan>", "Aktif");
        var mobileListing = NewListing(owner, categoryId, "Mobil bildirim testi", "Aktif");
        var hidden = NewListing(owner, categoryId, "Gizli ilan", "Gizli");
        var admin = new Profil { Id = Guid.NewGuid(), AdSoyad = "Test Yöneticisi", Rol = AppRoles.Administrator };
        db.Profiller.Add(admin);
        db.Ilanlar.AddRange(listing, mobileListing, hidden);
        await db.SaveChangesAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(IlanBildirimleriController).Assembly.FullName });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://report-tests.example",
            ["ConnectionStrings:Supabase"] = connection,
            ["Supabase:PublishableKey"] = "test-publishable-key",
            ["Supabase:StorageSecretKey"] = "sb_secret_test-fixture"
        });
        builder.Services.AddControllersWithViews();
        builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecurityDocumentTransformer>());
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = AuthCookie;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/AccessDenied";
        }).AddScheme<AuthenticationSchemeOptions, SupabaseAuthenticationHandler>("Supabase", _ => { });
        var auth = new ReportAuthTransport(owner, reporter, admin.Id);
        using var authHttp = new HttpClient(auth);
        var storage = new ListingPhotoDatabaseChecks.StorageTransport();
        using var storageHttp = new HttpClient(storage);
        builder.Services.AddSingleton(new SupabasePhotoStorage(storageHttp, builder.Configuration));
        builder.Services.AddSingleton(new SupabaseAuthClient(authHttp, builder.Configuration));
        builder.Services.AddCampusAuthorization();
        var timeouts = new WriteTimeouts();
        builder.Services.AddDbContext<FixCampusDbContext>(options => options.UseNpgsql(connection)
            .AddInterceptors(timeouts, new SaveTimeouts(timeouts)));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<IListingValidator, ListingValidator>();
        builder.Services.AddScoped<IListingService, ListingService>();
        builder.Services.AddScoped<ListingReportService>();

        await using var app = builder.Build();
        app.MapOpenApi();
        app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "fixCampus API v1"));
        app.UseCampusErrors();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
        await app.StartAsync();

        try
        {
            var address = new Uri(app.Urls.Single());
            var cookies = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);

            using var anonymous = Client(address, cookies);
            using var ownerClient = Client(address, cookies, owner);
            using var reporterClient = Client(address, cookies, reporter);
            var reportPath = $"/Ilanlar/Bildir/{listing.Id}";
            var hiddenPath = $"/Ilanlar/Bildir/{hidden.Id}";
            var detailPath = $"/Ilanlar/Detay/{listing.Id}";

            using var guestGet = await anonymous.GetAsync(reportPath);
            using var guestPost = await SubmitAsync(anonymous, reportPath, "Girişsiz istek");
            Require(IsRedirectTo(guestGet, "/Account/Login") && IsRedirectTo(guestPost, "/Account/Login"),
                "Oturum olmadan bildirim formuna erişildi.");
            using var ownerForm = await ownerClient.GetAsync(reportPath);
            Require(IsRedirectTo(ownerForm, "/Account/AccessDenied"), "İlan sahibinin kendi bildirim formuna erişimi engellenmedi.");
            var ownerDetail = await ownerClient.GetStringAsync(detailPath);
            Require(!ownerDetail.Contains(reportPath, StringComparison.Ordinal) &&
                (await reporterClient.GetStringAsync(detailPath)).Contains(reportPath, StringComparison.Ordinal),
                "Detay sayfasındaki İlanı Bildir bağlantısı yanlış kullanıcıya gösterildi.");
            using var hiddenForm = await reporterClient.GetAsync(hiddenPath);
            Require(hiddenForm.StatusCode == HttpStatusCode.NotFound, "Gizli ilan için bildirim formu açıldı.");

            var form = await reporterClient.GetStringAsync(reportPath);
            Require(form.Contains("name=\"Bildirim.Neden\"", StringComparison.Ordinal) && form.Contains("&lt;ilan&gt;", StringComparison.Ordinal),
                "Gerçek Razor formu veya güvenli ilan başlığı görüntülenmedi.");
            var ownerToken = Token(ownerDetail);
            await CheckListingFormsAsync(ownerClient, db, listing, ownerToken);
            await CheckWriteFailuresAsync(ownerClient, db, listing, ownerToken, timeouts);
            var csrf = Token(form);
            using var ownerPost = await SubmitAsync(ownerClient, reportPath, "Kendi ilanım", ownerToken);
            using var hiddenPost = await SubmitAsync(reporterClient, hiddenPath, "Gizli ilan", csrf);
            using var noCsrf = await SubmitAsync(reporterClient, reportPath, "Anahtarsız istek");
            using var blank = await SubmitAsync(reporterClient, reportPath, "   ", csrf);
            using var tooLong = await SubmitAsync(reporterClient, reportPath, new string('a', ListingReportInput.MaxReasonLength + 1), csrf);
            Require(IsRedirectTo(ownerPost, "/Account/AccessDenied") && hiddenPost.StatusCode == HttpStatusCode.NotFound,
                "Doğrudan POST ile sahiplik veya gizlilik denetimi aşıldı.");
            Require(noCsrf.StatusCode == HttpStatusCode.BadRequest &&
                blank.StatusCode == HttpStatusCode.BadRequest &&
                (await HtmlAsync(blank)).Contains("Bildirim nedenini yazın.", StringComparison.Ordinal) &&
                tooLong.StatusCode == HttpStatusCode.BadRequest &&
                (await HtmlAsync(tooLong)).Contains("en fazla 1000 karakter", StringComparison.Ordinal),
                "CSRF veya neden doğrulaması çalışmadı.");
            Require(!await db.Sikayetler.AnyAsync(s => s.IlanId == listing.Id || s.IlanId == hidden.Id),
                "Geçersiz istek veritabanına yazıldı.");

            const string reason = "İlanın açıklaması yanıltıcı.";
            var submissions = await Task.WhenAll(
                SubmitAsync(reporterClient, reportPath, $"  {reason}  ", csrf, owner, hidden.Id),
                SubmitAsync(reporterClient, reportPath, $"  {reason}  ", csrf, owner, hidden.Id));
            try
            {
                Require(submissions.Count(r => IsRedirectTo(r, reportPath)) == 1 &&
                    submissions.Count(r => r.StatusCode == HttpStatusCode.Conflict) == 1,
                    "Eşzamanlı iki bildirim tek kayıtla sonuçlanmadı.");
                var duplicate = submissions.Single(r => r.StatusCode == HttpStatusCode.Conflict);
                Require((await HtmlAsync(duplicate)).Contains("Tekrar göndermeniz gerekmiyor"),
                    "Tekrar bildirimin sonucu kullanıcıya açıklanmadı.");
            }
            finally
            {
                foreach (var response in submissions) response.Dispose();
            }

            var saved = await db.Sikayetler.AsNoTracking().SingleAsync(s => s.IlanId == listing.Id);
            Require(saved.BildirenId == reporter && saved.Durum == "Bekliyor" && saved.Neden == reason &&
                !await db.Sikayetler.AnyAsync(s => s.IlanId == hidden.Id), "Sahte form alanları gerçek kimliği, durumu veya ilanı değiştirdi.");
            var confirmation = WebUtility.HtmlDecode(await reporterClient.GetStringAsync(reportPath));
            Require(confirmation.Contains("Bu ilan için bildiriminiz kaydedildi.", StringComparison.Ordinal) &&
                !confirmation.Contains("name=\"Bildirim.Neden\"", StringComparison.Ordinal),
                "Kayıt sonrası bildirim onayı eksik.");

            Console.WriteLine("PASS: gerçek MVC/Razor ve PostgreSQL üzerinde ilan bildirimi, CSRF, sahiplik, gizlilik, tekrar engeli ve yönetim API bağlantısı.");
            using var guestApi = await ApiReportAsync(anonymous, null, mobileListing.Id, reason);
            using var ownerApi = await ApiReportAsync(anonymous, "owner", mobileListing.Id, reason);
            using var hiddenApi = await ApiReportAsync(anonymous, "reporter", hidden.Id, reason);
            using var missingApi = await ApiReportAsync(anonymous, "reporter", Guid.NewGuid(), reason);
            using var noIdApi = await ApiReportAsync(anonymous, "reporter", Guid.Empty, reason);
            using var blankApi = await ApiReportAsync(anonymous, "reporter", mobileListing.Id, " ");
            using var tooLongApi = await ApiReportAsync(anonymous, "reporter", mobileListing.Id, new string('a', 1001));
            using var crossClientDuplicate = await ApiReportAsync(anonymous, "reporter", listing.Id, reason);
            Require(guestApi.StatusCode == HttpStatusCode.Unauthorized && ownerApi.StatusCode == HttpStatusCode.Forbidden &&
                hiddenApi.StatusCode == HttpStatusCode.NotFound && missingApi.StatusCode == HttpStatusCode.NotFound &&
                noIdApi.StatusCode == HttpStatusCode.BadRequest && blankApi.StatusCode == HttpStatusCode.BadRequest &&
                tooLongApi.StatusCode == HttpStatusCode.BadRequest && crossClientDuplicate.StatusCode == HttpStatusCode.Conflict,
                "Mobil istek sözleşmesi, sahiplik veya web/mobil tekrar engeli hatalı.");
            Require(!await db.Sikayetler.AnyAsync(s => s.IlanId == mobileListing.Id || s.IlanId == hidden.Id),
                "Geçersiz mobil istek veritabanına yazıldı.");

            using var mobileResponse = await ApiReportAsync(anonymous, "reporter", mobileListing.Id, $"  {reason}  ");
            using var repeatedMobile = await ApiReportAsync(anonymous, "reporter", mobileListing.Id, reason);
            var mobileSaved = await db.Sikayetler.AsNoTracking().SingleAsync(s => s.IlanId == mobileListing.Id);
            Require(mobileResponse.StatusCode == HttpStatusCode.NoContent && repeatedMobile.StatusCode == HttpStatusCode.Conflict &&
                mobileSaved.BildirenId == reporter && mobileSaved.Durum == "Bekliyor" && mobileSaved.Neden == reason,
                "Mobil bildirim 204 döndürmedi, doğru kimlikle kaydolmadı veya tekrar gönderilebildi.");
            Require((await reporterClient.GetStringAsync($"/Ilanlar/Bildir/{mobileListing.Id}"))
                .Contains("bildiriminiz kaydedildi.", StringComparison.Ordinal),
                "Mobil bildirim web formunda tanınmadı.");

            using var studentModeration = new HttpRequestMessage(HttpMethod.Get, "/api/yonetim/sikayetler");
            studentModeration.Headers.Authorization = new("Bearer", "reporter");
            using var denied = await anonymous.SendAsync(studentModeration);
            using var adminModeration = new HttpRequestMessage(HttpMethod.Get, "/api/yonetim/sikayetler");
            adminModeration.Headers.Authorization = new("Bearer", "admin");
            using var pending = await anonymous.SendAsync(adminModeration);
            Require(denied.StatusCode == HttpStatusCode.Forbidden && pending.StatusCode == HttpStatusCode.OK,
                "Bekleyen bildirim listesi yönetici yetkisini doğru uygulamadı.");
            var reports = await pending.Content.ReadFromJsonAsync<List<AdminComplaintResponse>>();
            Require(reports is not null && reports.Any(report => report.Id == saved.Id) &&
                reports.Any(report => report.Id == mobileSaved.Id && report.IlanId == mobileListing.Id && report.Neden == reason),
                "Web veya Flutter bildirimi gerçek yönetim API yanıtında görünmedi.");
            Console.WriteLine("PASS: Flutter JSON → POST /api/sikayetler 204 → bekleyen yönetici listesi, 400/401/403/404/409 ve web-mobil tek kayıt.");

            // Gizli ilanı sahibi silemediği için bu prova yalnızca geçici test veritabanında çalışır.
            using var hide = new HttpRequestMessage(HttpMethod.Put, $"/api/yonetim/sikayetler/{mobileSaved.Id}");
            hide.Headers.Authorization = new("Bearer", "admin");
            hide.Content = JsonContent.Create(new { gizle = true });
            using var reviewed = await anonymous.SendAsync(hide);
            Require(reviewed.StatusCode == HttpStatusCode.OK &&
                await reviewed.Content.ReadFromJsonAsync<AdminComplaintResponse>() is { Durum: "Incelendi", IlanDurum: "Gizli" } &&
                await db.Ilanlar.AnyAsync(x => x.Id == mobileListing.Id && x.Durum == "Gizli"),
                "Yönetici şikâyeti kapatıp ilanı gizleyemedi.");
            foreach (var token in new[] { "owner", "reporter" })
            {
                using var detail = new HttpRequestMessage(HttpMethod.Get, $"/api/ilanlar/{mobileListing.Id}");
                detail.Headers.Authorization = new("Bearer", token);
                using var response = await anonymous.SendAsync(detail);
                Require(response.StatusCode == HttpStatusCode.NotFound, "Gizlenen ilan öğrenciye görünüyor.");
            }
            Console.WriteLine("PASS: HTTP üzerinden gizle=true, incelenen şikâyet ve iki öğrenci için 404.");

            // Exercise the same HTTP client as --full without real Supabase credentials or shared data.
            var before = await CountsAsync(db);
            foreach (var full in new[] { false, true })
            {
                string[] users = full ? ["owner", "reporter", "admin"] : ["owner", "reporter"];
                var accounts = new Queue<string>(users);
                auth.LoggedOut.Clear();
                var checks = new LiveApiChecks(anonymous);
                await checks.CheckSwaggerAsync();
                await checks.RunAsync(_ => ($"{accounts.Dequeue()}@example.test", "test-password"), full);
                Require(await CountsAsync(db) == before && storage.Objects.IsEmpty && auth.LoggedOut.SetEquals(users),
                    "API kontrolünden sonra test verisi, dosya veya oturum kaldı.");
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static async Task CheckListingFormsAsync(HttpClient client, FixCampusDbContext db, Ilan listing, string csrf)
    {
        var categories = await client.GetFromJsonAsync<List<CategoryDto>>("/Ilanlar/Kategoriler?tur=kAYiP");
        Require(categories is not null && categories.Any(c => c.Id == listing.KategoriId) &&
            categories.All(c => c.Tur == "Kayip"), "İlan formunun kategori listesi hatalı.");
        var count = await db.Ilanlar.CountAsync();
        foreach (var path in new[] { "/Ilanlar/Yeni", $"/Ilanlar/Duzenle/{listing.Id}" })
        {
            var html = await client.GetStringAsync(path + "?tur=Kayip");
            Require(html.Contains("id=\"kategoriSelect\"") && html.Contains(listing.KategoriId.ToString()) &&
                !Regex.IsMatch(html, """<button type="submit"[^>]+disabled"""), "Geçerli ilan formu devre dışı kaldı.");
            var fields = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrf, ["Tur"] = "Kayip", ["KategoriId"] = listing.KategoriId.ToString(),
                ["Baslik"] = " ", ["Aciklama"] = "Korunan açıklama", ["Yer"] = "Kütüphane"
            };
            using var invalid = await client.PostAsync(path, new FormUrlEncodedContent(fields));
            var rendered = await HtmlAsync(invalid);
            Require(invalid.StatusCode == HttpStatusCode.BadRequest && rendered.Contains("Başlık alanı zorunludur") &&
                rendered.Contains("Korunan açıklama") && rendered.Contains("Kütüphane"),
                $"Hatalı formda alan mesajı veya girilen değerler kayboldu ({path}, {invalid.StatusCode}).");
            fields["Baslik"] = "Geçersiz kategori testi";
            fields["KategoriId"] = Guid.NewGuid().ToString();
            using var gone = await client.PostAsync(path, new FormUrlEncodedContent(fields));
            var goneHtml = await HtmlAsync(gone);
            Require(gone.StatusCode == HttpStatusCode.BadRequest && goneHtml.Contains("kategori sistemde bulunamadı") &&
                goneHtml.Contains("<option value=\"\">Kategori seçin</option>") &&
                goneHtml.Contains("Başka bir tür seçin") == path.EndsWith("/Yeni", StringComparison.Ordinal),
                "Silinmiş kategori kullanıcıya açıklanmadı.");
            fields["KategoriId"] = "invalid-id";
            using var invalidId = await client.PostAsync(path, new FormUrlEncodedContent(fields));
            Require(invalidId.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(invalidId)).Contains("Geçerli bir kategori seçin"),
                "Geçersiz kategori için anlaşılır alan mesajı yok.");
        }
        Require(count == await db.Ilanlar.CountAsync() &&
            (await db.Ilanlar.AsNoTracking().SingleAsync(x => x.Id == listing.Id)).Baslik == listing.Baslik,
            "Geçersiz form bir ilan ekledi veya mevcut kaydı değiştirdi.");
        using var missing = await client.GetAsync($"/Ilanlar/Detay/{Guid.NewGuid()}");
        Require(missing.StatusCode == HttpStatusCode.NotFound && (await HtmlAsync(missing)).Contains("İlanlara dön"),
            "Eksik ilanda güvenli geri dönüş yok.");
        Console.WriteLine("PASS: Razor ilan formları, kategori kontrolü, veri koruma, hatalı istekte yazmama ve 404.");
    }

    private static async Task CheckWriteFailuresAsync(HttpClient client, FixCampusDbContext db, Ilan listing,
        string csrf, WriteTimeouts timeouts)
    {
        var profile = await db.Profiller.AsNoTracking().SingleAsync(p => p.Id == listing.SahipId);
        var membership = profile.OlusturulmaTarihi.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
        var count = await db.Ilanlar.CountAsync();
        timeouts.Enabled = true;
        try
        {
            foreach (var (name, status) in new[] { ("X", 400), ("Korunan Ad", 503) })
            {
                using var result = await client.PostAsync("/Account/Profile", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrf, ["FullName"] = name, ["StudentNo"] = "99999999",
                    ["MemberSince"] = "fake-date", ["Role"] = "Yonetici"
                }));
                var html = await HtmlAsync(result);
                Require((int)result.StatusCode == status && html.Contains(membership) && html.Contains("12345678") &&
                    html.Contains($"value=\"{name}\"") && !html.Contains("fake-date") && !html.Contains("99999999"),
                    $"Profil bilgileri hata dönüşünde korunmadı ({result.StatusCode}).");
            }

            foreach (var (path, status) in new[] { ("/Ilanlar/Yeni", "Aktif"),
                ($"/Ilanlar/Duzenle/{listing.Id}", "Aktif"), ($"/Ilanlar/Duzenle/{listing.Id}", "Cozuldu") })
            {
                timeouts.FailSave = status == "Aktif";
                var title = timeouts.FailSave ? "Korunan başlık" : listing.Baslik;
                using var response = await client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrf, ["Tur"] = "Kayip", ["KategoriId"] = listing.KategoriId.ToString(),
                    ["Baslik"] = title, ["Aciklama"] = listing.Aciklama, ["Yer"] = listing.Yer, ["Durum"] = status
                }));
                var html = await HtmlAsync(response);
                Require(response.StatusCode == HttpStatusCode.ServiceUnavailable && html.Contains("id=\"kategoriSelect\"") &&
                    html.Contains(title) && html.Contains(listing.Aciklama) && html.Contains("tekrar", StringComparison.OrdinalIgnoreCase),
                    $"Zaman aşımında form kayboldu ({path}, {status}, {response.StatusCode}).");
            }
        }
        finally { timeouts.Enabled = false; }
        var saved = await db.Ilanlar.AsNoTracking().SingleAsync(x => x.Id == listing.Id);
        Require(timeouts.SaveFailures == 2 && timeouts.SqlFailures == 2 && saved.Durum == listing.Durum &&
            saved.Baslik == listing.Baslik && await db.Ilanlar.CountAsync() == count, "Yazma hatası denetimi eksik.");
        Console.WriteLine("PASS: profil 400/503, e-posta yedeği, üyelik tarihi ve üç yazma zaman aşımında form koruması.");
    }

    private sealed class WriteTimeouts : DbCommandInterceptor
    {
        public bool Enabled, FailSave;
        public int SqlFailures, SaveFailures;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(System.Data.Common.DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && (command.CommandText.Contains("INSERT INTO \"Profiller\"") ||
                            command.CommandText.Contains("UPDATE \"Ilanlar\"")))
            {
                SqlFailures++;
                throw new TaskCanceledException("Simulated database timeout");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class SaveTimeouts(WriteTimeouts timeouts) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (timeouts.Enabled && timeouts.FailSave)
            {
                timeouts.SaveFailures++;
                throw new TaskCanceledException("Simulated save timeout");
            }
            return ValueTask.FromResult(result);
        }
    }

    private static Ilan NewListing(Guid owner, Guid category, string title, string status) => new()
    {
        SahipId = owner, KategoriId = category, Tur = "Kayip", Baslik = title,
        Aciklama = "Bildirim formu deneme ilanı", Yer = "Kampüs", Durum = status
    };

    private static HttpClient Client(Uri address, CookieAuthenticationOptions options, Guid? userId = null)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        if (userId is { } user)
        {
            var identity = new ClaimsIdentity(
                [new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, AppRoles.Student),
                 new(ClaimTypes.Email, "12345678@ogrenci.ankara.edu.tr")],
                CookieAuthenticationDefaults.AuthenticationScheme);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme);
            handler.CookieContainer.Add(address, new Cookie(AuthCookie, options.TicketDataFormat.Protect(ticket), "/"));
        }
        return new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
    }

    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string path, string reason, string? token = null,
        Guid? claimedReporter = null, Guid? claimedListing = null)
    {
        var fields = new Dictionary<string, string> { ["Bildirim.Neden"] = reason };
        if (token is not null) fields["__RequestVerificationToken"] = token;
        if (claimedReporter is { } user) fields["Bildirim.BildirenId"] = user.ToString();
        if (claimedListing is { } listing) fields["id"] = listing.ToString();
        fields["Bildirim.Durum"] = "Incelendi";
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(path, content);
    }

    private static async Task<HttpResponseMessage> ApiReportAsync(HttpClient client, string? token, Guid listingId, string reason)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sikayetler");
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        request.Content = JsonContent.Create(new { ilanId = listingId, neden = reason, bildirenId = Guid.Empty, durum = "Incelendi" });
        return await client.SendAsync(request);
    }

    private static async Task<(int, int, int, int, int)> CountsAsync(FixCampusDbContext db) =>
        (await db.Ilanlar.CountAsync(), await db.Kategoriler.CountAsync(), await db.Sikayetler.CountAsync(),
            await db.IlanFotograflari.CountAsync(), await db.Katilimlar.CountAsync());

    private sealed class ReportAuthTransport(Guid owner, Guid reporter, Guid admin) : HttpMessageHandler
    {
        public HashSet<string> LoggedOut { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/auth/v1/token")
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
                var token = body.GetProperty("email").GetString()!.Split('@')[0];
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = token }) };
            }
            var subject = request.Headers.Authorization?.Parameter switch
            {
                "owner" => owner,
                "reporter" => reporter,
                "admin" => admin,
                _ => Guid.Empty
            };
            if (subject == Guid.Empty) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (request.RequestUri.AbsolutePath == "/auth/v1/logout")
            {
                LoggedOut.Add(request.Headers.Authorization!.Parameter!);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = subject }) };
        }
    }

    private static string Token(string html)
    {
        var token = Regex.Match(html, """name="__RequestVerificationToken"[^>]+value="([^"]+)""");
        Require(token.Success, "Formun CSRF belirteci yok.");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    private static bool IsRedirectTo(HttpResponseMessage response, string path)
    {
        var location = response.Headers.Location;
        return response.StatusCode == HttpStatusCode.Redirect && location is not null &&
            (location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?')[0]) == path;
    }

    private static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
