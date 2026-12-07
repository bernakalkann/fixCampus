using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Controllers;
using FixCampus.Web.Controllers.Api;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

internal static class ListingReportWebDatabaseChecks
{
    private const string AuthCookie = "FixCampus.ReportTests";

    public static async Task RunAsync(FixCampusDbContext db, string connection, Guid owner, Guid reporter, Guid categoryId)
    {
        var listing = NewListing(owner, categoryId, "Bildirim testi <ilan>", "Aktif");
        var hidden = NewListing(owner, categoryId, "Gizli ilan", "Gizli");
        db.Ilanlar.AddRange(listing, hidden);
        await db.SaveChangesAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(IlanBildirimleriController).Assembly.FullName });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllersWithViews();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = AuthCookie;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/AccessDenied";
        });
        builder.Services.AddAuthorization();
        builder.Services.AddDbContext<FixCampusDbContext>(options => options.UseNpgsql(connection));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<IListingValidator, ListingValidator>();
        builder.Services.AddScoped<IListingService, ListingService>();

        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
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

            var result = await new ModerationController(db).ListComplaints();
            Require(result is OkObjectResult { Value: List<AdminComplaintResponse> reports } &&
                reports.Any(report => report.Id == saved.Id && report.IlanId == listing.Id && report.Neden == reason),
                "Öğrencinin bildirimi mevcut yönetim API’sinde görünmedi.");

            Console.WriteLine("PASS: gerçek MVC/Razor ve PostgreSQL üzerinde ilan bildirimi, CSRF, sahiplik, gizlilik, tekrar engeli ve yönetim API bağlantısı.");
        }
        finally
        {
            await app.StopAsync();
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
                [new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, AppRoles.Student)],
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
