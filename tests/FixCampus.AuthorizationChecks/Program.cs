using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FixCampus.Web.Auth;
using FixCampus.Web.Authorization;
using FixCampus.Web.Controllers.Api;
using FixCampus.Web.Data;
using FixCampus.Web.OpenApi;
using FixCampus.Web.Services;
using FixCampus.Web.Networking;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;

// Optional SELECT-only check against a configured project's existing profile.
if (args.Length == 2 && args[0] == "--live-role-read" && Guid.TryParse(args[1], out var existingUserId))
{
    var liveConfiguration = new ConfigurationBuilder()
        .AddUserSecrets(typeof(ProfileRoleReader).Assembly).AddEnvironmentVariables().Build();
    var connection = liveConfiguration.GetConnectionString("Supabase")
        ?? throw new InvalidOperationException("ConnectionStrings:Supabase eksik.");
    await using var db = new FixCampusDbContext(new DbContextOptionsBuilder<FixCampusDbContext>().UseNpgsql(connection).Options);
    var role = await new ProfileRoleReader(db).ReadAsync(existingUserId, CancellationToken.None);
    if (role is not (AppRoles.Student or AppRoles.Administrator)) throw new Exception("Existing profile has no valid application role.");
    Console.WriteLine($"PASS: live profile role SELECT ({role}); no writes.");
    return;
}

ListingValidationChecks.Run();
// Exercise the real HTTP authentication/authorization pipeline; external services are deterministic fakes.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Supabase:Url"] = "https://example.supabase.co",
    ["Supabase:PublishableKey"] = "test-public-key"
});
var roleStore = new TestRoleStore();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecurityDocumentTransformer>());
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(AccessController).Assembly);
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.AddLocalFlutterCors();
builder.Services.AddDbContext<FixCampusDbContext>(options => options.UseNpgsql(
    "Host=127.0.0.1;Database=unused;Username=test;Password=test"));
builder.Services.AddSingleton(new SupabaseAuthClient(new HttpClient(new TestAuthTransport()), builder.Configuration));
builder.Services.AddHttpClient<SupabasePhotoStorage>();
// Match the web app: MVC uses cookies; API endpoints must explicitly use Bearer.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => options.EventsType = typeof(SupabaseCookieEvents))
    .AddScheme<AuthenticationSchemeOptions, SupabaseAuthenticationHandler>("Supabase", _ => { });
builder.Services.AddRateLimiter(options => options.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("auth-checks")));
builder.Services.AddScoped<SupabaseCookieEvents>();
builder.Services.AddSingleton(System.Reflection.DispatchProxy.Create<IListingService, UnavailableListings>());
builder.Services.AddCampusAuthorization();
builder.Services.Replace(ServiceDescriptor.Singleton<IProfileRoleReader>(roleStore));
var inProcess = args.Contains("--in-process") ? new InProcessServer() : null;
if (inProcess is not null) builder.Services.AddSingleton<IServer>(inProcess);
await using var app = builder.Build();
app.UseRouting();
app.UseLocalFlutterCors();
app.UseCampusErrors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// Check the real profile endpoint's authorization without executing shared-database SQL.
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/api/profil")
    {
        await context.Response.WriteAsJsonAsync(new { userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) });
        return;
    }
    await next();
});
app.MapControllers();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapGet("/web-failure", (HttpContext _) => Task.FromException(new TimeoutException("internal-only"))).ExcludeFromDescription();
app.MapGet("/api/failure", (HttpContext _) => Task.FromException(new Exception("internal-only"))).ExcludeFromDescription();
app.MapGet("/api/failure/{kind}", (HttpContext context, string kind) =>
{
    if (kind == "abort") context.RequestAborted = new CancellationToken(canceled: true);
    return Task.FromException(kind switch
    {
        "conflict" => new DbUpdateConcurrencyException("internal-only"),
        "timeout" => new TimeoutException("internal-only"),
        "database" => new Npgsql.NpgsqlException("internal-only"),
        _ => new TaskCanceledException("internal-only")
    });
}).ExcludeFromDescription();
app.MapOpenApi();
app.MapGet("/auth-only", () => Results.Ok())
    .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = "Supabase" });
app.MapGet("/web-only", () => Results.Ok()).RequireAuthorization();
app.MapGet("/web-admin", () => Results.Ok())
    .RequireAuthorization(new AuthorizeAttribute { Roles = AppRoles.Administrator });
Console.WriteLine("Starting HTTP authorization/OpenAPI checks...");
await app.StartAsync();
try
{
    var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    Console.WriteLine("HTTP test server started.");
    using var http = new HttpClient(inProcess?.CreateHandler() ??
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address) };
    var cookieOptions = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
        .Get(CookieAuthenticationDefaults.AuthenticationScheme);
    string Cookie(Guid userId, string? token, string role)
    {
        var properties = new AuthenticationProperties();
        if (token is not null) properties.StoreTokens(new[] { new AuthenticationToken { Name = "access_token", Value = token } });
        var identity = new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties, CookieAuthenticationDefaults.AuthenticationScheme);
        return cookieOptions.Cookie.Name + "=" + cookieOptions.TicketDataFormat.Protect(ticket);
    }
    var webCookie = Cookie(TestRoleStore.StudentId, "student", AppRoles.Student);
    var adminCookie = Cookie(TestRoleStore.AdminId, "admin", AppRoles.Administrator);
    var count = 0;
    async Task Check(string path, string? token, HttpStatusCode expected, string? expectedRole = null, bool forgedHeaders = false, string? cookie = null, HttpMethod? method = null, string? json = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        if (forgedHeaders)
        {
            request.Headers.Add("X-Role", AppRoles.Administrator);
            request.Headers.Add("X-User-Id", TestRoleStore.AdminId.ToString());
        }
        using var response = await http.SendAsync(request);
        if (response.StatusCode != expected)
            throw new Exception($"{path}: expected {(int)expected}, received {(int)response.StatusCode}.");
        if (expectedRole is not null)
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (body.RootElement.GetProperty("role").GetString() != expectedRole ||
                !body.RootElement.GetProperty("allowed").GetBoolean())
                throw new Exception("Access response did not use the trusted profile role.");
        }
        if (path.StartsWith("/api/") || path == "/auth-only")
        {
            if (expected is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable)
            {
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (!body.RootElement.TryGetProperty("message", out _)) throw new Exception("Expected a JSON access error.");
            }
        }
        count++;
    }
    await Check("/api/durum", null, HttpStatusCode.OK);
    var listingPath = "/api/ilanlar/11111111-1111-4111-8111-111111111111";
    foreach (var (path, method) in new[] { ("/api/ilanlar", HttpMethod.Get), (listingPath, HttpMethod.Get),
        (listingPath + "/cozuldu", HttpMethod.Put), (listingPath + "/aktif", HttpMethod.Put),
        ("/api/ilanlar", HttpMethod.Post), (listingPath, HttpMethod.Put), (listingPath, HttpMethod.Delete),
        (listingPath + "/katilim", HttpMethod.Put), (listingPath + "/katilim", HttpMethod.Delete),
        (listingPath + "/katilimcilar", HttpMethod.Get),
        (listingPath + "/fotograf", HttpMethod.Get), (listingPath + "/fotograf", HttpMethod.Post),
        (listingPath + "/fotograf", HttpMethod.Delete),
        ("/api/kategoriler", HttpMethod.Get), ("/api/sikayetler", HttpMethod.Post) })
    {
        await Check(path, null, HttpStatusCode.Unauthorized, method: method);
        await Check(path, "invalid", HttpStatusCode.Unauthorized, method: method);
        await Check(path, "missing-profile", HttpStatusCode.Forbidden, method: method);
        await Check(path, null, HttpStatusCode.Unauthorized, cookie: webCookie, method: method);
    }
    var categoryPath = "/api/kategoriler/11111111-1111-4111-8111-111111111111";
    var complaintPath = "/api/yonetim/sikayetler/11111111-1111-4111-8111-111111111111";
    var validCategoryJson = """{"ad":"Kampüs Yaşamı","tur":"Sosyal"}""";
    var validReviewJson = """{"gizle":false}""";
    foreach (var (path, method, json) in new[]
    {
        ("/api/kategoriler", HttpMethod.Post, (string?)validCategoryJson),
        (categoryPath, HttpMethod.Put, (string?)validCategoryJson),
        (categoryPath, HttpMethod.Delete, (string?)null),
        ("/api/yonetim/sikayetler", HttpMethod.Get, (string?)null),
        (complaintPath, HttpMethod.Put, (string?)validReviewJson)
    })
    {
        await Check(path, null, HttpStatusCode.Unauthorized, method: method, json: json);
        await Check(path, "invalid", HttpStatusCode.Unauthorized, method: method, json: json);
        await Check(path, null, HttpStatusCode.Unauthorized, cookie: webCookie, method: method, json: json);
        await Check(path, null, HttpStatusCode.Unauthorized, cookie: adminCookie, method: method, json: json);
        await Check(path, "missing-profile", HttpStatusCode.Forbidden, method: method, json: json);
        await Check(path, "unknown-role", HttpStatusCode.Forbidden, method: method, json: json);
        await Check(path, "student", HttpStatusCode.Forbidden, method: method, json: json);
        await Check(path, "student", HttpStatusCode.Forbidden, forgedHeaders: true, method: method, json: json);
        roleStore.AdminRole = AppRoles.Student;
        await Check(path, "admin", HttpStatusCode.Forbidden, method: method, json: json);
        roleStore.AdminRole = AppRoles.Administrator;
        roleStore.Unavailable = true;
        await Check(path, "admin", HttpStatusCode.ServiceUnavailable, method: method, json: json);
        roleStore.Unavailable = false;
        await Check(path, "auth-unavailable", HttpStatusCode.ServiceUnavailable, method: method, json: json);
    }
    // Invalid admin management payloads must be rejected with 400 before hitting the database.
    foreach (var json in new[] { "{}", "null", "{", """{"ad":" ","tur":"Sosyal"}""", """{"ad":"A","tur":"Sosyal"}""", """{"ad":"Geçerli","tur":"Root"}""" })
    {
        await Check("/api/kategoriler", "admin", HttpStatusCode.BadRequest, method: HttpMethod.Post, json: json);
        await Check(categoryPath, "admin", HttpStatusCode.BadRequest, method: HttpMethod.Put, json: json);
    }
    await Check("/api/yonetim/sikayetler?durum=Gecersiz", "admin", HttpStatusCode.BadRequest);
    using (var upload = new HttpRequestMessage(HttpMethod.Post, listingPath + "/fotograf"))
    {
        using var form = new MultipartFormDataContent();
        using var invalidImage = new ByteArrayContent(Encoding.UTF8.GetBytes("Invalid photo body"));
        invalidImage.Headers.ContentType = new("image/png");
        form.Add(invalidImage, "dosya", "sample.png");
        upload.Content = form;
        upload.Headers.Authorization = new("Bearer", "student");
        using var response = await http.SendAsync(upload);
        if (response.StatusCode != HttpStatusCode.UnsupportedMediaType)
            throw new Exception("Multipart photo upload did not validate the image bytes.");
        count++;
    }
    foreach (var (origin, allowed) in new[] { ("http://localhost:5173", true),
        ("http://127.0.0.1:49832", true), ("http://[::1]:5173", true),
        ("https://example.org", false), ("http://localhost.example.org:5173", false), ("null", false) })
    {
        using var preflight = new HttpRequestMessage(HttpMethod.Options, listingPath + "/katilim");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        using var result = await http.SendAsync(preflight);
        var hasOrigin = result.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins);
        if (result.StatusCode != HttpStatusCode.NoContent ||
            (allowed ? !hasOrigin || origins!.Single() != origin : hasOrigin) ||
            result.Headers.Contains("Access-Control-Allow-Credentials"))
            throw new Exception("Flutter web CORS origin policy did not match the expected result.");
        if (allowed &&
            (!result.Headers.GetValues("Access-Control-Allow-Methods").Any(x => x.Contains("PUT")) ||
             !result.Headers.GetValues("Access-Control-Allow-Headers").Any(x =>
                 x.Contains("Authorization", StringComparison.OrdinalIgnoreCase))))
            throw new Exception("Participation preflight did not allow the required method and header.");
        count++;
    }

    using (var crossOriginJoin = new HttpRequestMessage(HttpMethod.Put, listingPath + "/katilim"))
    {
        crossOriginJoin.Headers.Add("Origin", "http://localhost:5173");
        using var response = await http.SendAsync(crossOriginJoin);
        // The in-process server does not fire response OnStarting callbacks.
        if (response.StatusCode != HttpStatusCode.Unauthorized ||
            (inProcess is null && (!response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins) ||
                origins.Single() != "http://localhost:5173")))
            throw new Exception("Allowing a Flutter web origin changed the Bearer requirement.");
        count++;
    }
    // These requests must be rejected before any database query is attempted.
    foreach (var json in new[] { "{}", "null", "{", """
        {"baslik":"Geçersiz","aciklama":"Açıklama","yer":"Kampüs","tur":"Root",
         "kategoriId":"11111111-1111-4111-8111-111111111111"}
        """, """
        {"baslik":"Geçersiz","aciklama":"Açıklama","yer":"Kampüs","tur":"Sosyal",
         "kategoriId":"11111111-1111-4111-8111-111111111111"}
        """ })
    {
        await Check("/api/ilanlar", "student", HttpStatusCode.BadRequest, method: HttpMethod.Post, json: json);
        await Check(listingPath, "student", HttpStatusCode.BadRequest, method: HttpMethod.Put, json: json);
    }
    foreach(var method in new[] { HttpMethod.Post, HttpMethod.Put })
    {
        using var request = new HttpRequestMessage(method, method == HttpMethod.Post ? "/api/ilanlar" : listingPath);
        request.Headers.Authorization = new("Bearer", "student");
        request.Content = new StringContent("""
            {"baslik":"Geçerli ilan","aciklama":"Açıklama","yer":"Kampüs","tur":"Sosyal",
            "kategoriId":"11111111-1111-4111-8111-111111111111","bulusmaTarihi":"2000-01-01T15:00:00+03:00"}
            """, Encoding.UTF8,"application/json");
        using var response=await http.SendAsync(request);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if(response.StatusCode!=HttpStatusCode.BadRequest ||
            !body.RootElement.GetProperty("errors").GetProperty("BulusmaTarihi").EnumerateArray()
                .Any(x=>x.GetString()=="Buluşma tarihi gelecekte olmalıdır."))
            throw new Exception("Geçmiş tarih için alan bazlı Türkçe 400 yanıtı dönmedi.");
        count++;
    }
    await Check("/api/yetki/ogrenci", null, HttpStatusCode.Unauthorized);
    await Check("/api/yetki/yonetici", null, HttpStatusCode.Unauthorized);
    await Check("/api/yetki/yonetici", "invalid", HttpStatusCode.Unauthorized);
    await Check("/api/yetki/ogrenci", "student", HttpStatusCode.OK, AppRoles.Student);
    await Check("/api/yetki/yonetici", "student", HttpStatusCode.Forbidden);
    await Check("/api/yetki/yonetici", "student", HttpStatusCode.Forbidden, forgedHeaders: true);
    await Check("/api/yetki/ogrenci", "admin", HttpStatusCode.OK, AppRoles.Administrator);
    await Check("/api/yetki/yonetici", "admin", HttpStatusCode.OK, AppRoles.Administrator);
    await Check("/api/yetki/ogrenci", "missing-profile", HttpStatusCode.Forbidden);
    await Check("/api/yetki/yonetici", "missing-profile", HttpStatusCode.Forbidden);
    await Check("/api/yetki/ogrenci", "unknown-role", HttpStatusCode.Forbidden);
    await Check("/auth-only", "missing-profile", HttpStatusCode.OK);
    roleStore.AdminRole = AppRoles.Student;
    await Check("/api/yetki/yonetici", "admin", HttpStatusCode.Forbidden);
    roleStore.AdminRole = AppRoles.Administrator;
    roleStore.Unavailable = true;
    await Check("/api/yetki/ogrenci", "student", HttpStatusCode.ServiceUnavailable);
    roleStore.Unavailable = false;
    await Check("/api/yetki/yonetici", "auth-unavailable", HttpStatusCode.ServiceUnavailable);
    await Check("/api/profil", "student", HttpStatusCode.OK);
    await Check("/api/profil", "student", HttpStatusCode.OK, method: HttpMethod.Put);
    await Check("/api/profil", null, HttpStatusCode.Unauthorized);
    await Check("/api/profil", "invalid", HttpStatusCode.Unauthorized);
    await Check("/api/profil", null, HttpStatusCode.Unauthorized, cookie: webCookie);
    await Check("/api/profil", null, HttpStatusCode.Unauthorized, cookie: webCookie, method: HttpMethod.Put);
    await Check("/api/profil", "auth-unavailable", HttpStatusCode.ServiceUnavailable);
    await Check("/api/auth/cikis", null, HttpStatusCode.Unauthorized, method: HttpMethod.Post);
    await Check("/api/auth/cikis", null, HttpStatusCode.Unauthorized, cookie: webCookie, method: HttpMethod.Post);
    await Check("/api/auth/cikis", "student", HttpStatusCode.NoContent, method: HttpMethod.Post);
    await Check("/web-only", null, HttpStatusCode.Redirect);
    await Check("/web-only", null, HttpStatusCode.OK, cookie: webCookie);
    await Check("/web-admin", null, HttpStatusCode.OK, cookie: adminCookie);
    roleStore.Unavailable = true;
    await Check("/web-admin", null, HttpStatusCode.ServiceUnavailable, cookie: adminCookie);
    roleStore.Unavailable = false;
    roleStore.AdminRole = AppRoles.Student;
    await Check("/web-admin", null, HttpStatusCode.Redirect, cookie: adminCookie);
    roleStore.AdminRole = AppRoles.Administrator;
    await Check("/web-admin", null, HttpStatusCode.Forbidden,
        cookie: Cookie(Guid.Parse("33333333-3333-4333-8333-333333333333"), "missing-profile", AppRoles.Administrator));
    await Check("/web-only", null, HttpStatusCode.Forbidden,
        cookie: Cookie(Guid.Parse("44444444-4444-4444-8444-444444444444"), "unknown-role", AppRoles.Student));
    await Check("/web-only", null, HttpStatusCode.Redirect,
        cookie: Cookie(TestRoleStore.StudentId, null, AppRoles.Student));
    await Check("/web-only", null, HttpStatusCode.Redirect,
        cookie: Cookie(TestRoleStore.StudentId, "expired-token", AppRoles.Student));
    await Check("/web-admin", null, HttpStatusCode.Redirect,
        cookie: Cookie(TestRoleStore.AdminId, "student", AppRoles.Administrator));
    await Check("/web-admin", null, HttpStatusCode.ServiceUnavailable,
        cookie: Cookie(TestRoleStore.AdminId, "auth-unavailable", AppRoles.Administrator));
    await Check("/web-admin", null, HttpStatusCode.Redirect,
        cookie: Cookie(TestRoleStore.AdminId, "dev-admin-access-token", AppRoles.Administrator));
    await WebErrorChecks.RunAsync(http, webCookie);
    if (inProcess is null) await WebErrorChecks.CheckCorsAndCancellationAsync(http);
    await Check("/web-admin", null, HttpStatusCode.Redirect,
        cookie: Cookie(TestRoleStore.StudentId, "student", AppRoles.Administrator));
    using var document = JsonDocument.Parse(await http.GetStringAsync("/openapi/v1.json"));
    var root = document.RootElement;
    if (root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer").GetProperty("scheme").GetString() != "bearer")
        throw new Exception("Swagger Bearer scheme missing.");
    var paths = root.GetProperty("paths");
    foreach (var (path, method, status) in new[] { ("/api/ilanlar", "get", "200"),
        ("/api/ilanlar/{id}/cozuldu", "put", "200"), ("/api/ilanlar/{id}/aktif", "put", "200"),
        ("/api/ilanlar", "post", "201"), ("/api/ilanlar/{id}", "get", "200"),
        ("/api/ilanlar/{id}", "put", "200"), ("/api/ilanlar/{id}", "delete", "204"),
        ("/api/ilanlar/{id}/katilim", "put", "200"), ("/api/ilanlar/{id}/katilim", "delete", "200"),
        ("/api/ilanlar/{id}/katilimcilar", "get", "200"),
        ("/api/ilanlar/{id}/fotograf", "get", "200"), ("/api/ilanlar/{id}/fotograf", "post", "201"),
        ("/api/ilanlar/{id}/fotograf", "delete", "204"),
        ("/api/kategoriler", "get", "200"), ("/api/kategoriler", "post", "201"),
        ("/api/kategoriler/{id}", "put", "200"), ("/api/kategoriler/{id}", "delete", "204"),
        ("/api/sikayetler", "post", "204"),
        ("/api/yonetim/sikayetler", "get", "200"), ("/api/yonetim/sikayetler/{id}", "put", "200") })
    {
        var operation = paths.GetProperty(path).GetProperty(method);
        if (!operation.GetProperty("security")[0].TryGetProperty("Bearer", out _) ||
            !operation.GetProperty("responses").TryGetProperty(status, out _))
            throw new Exception("Listing/category operation missing response or Bearer documentation.");
        count++;
    }
    var photoUpload = paths.GetProperty("/api/ilanlar/{id}/fotograf").GetProperty("post");
    if (!photoUpload.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _))
        throw new Exception("Photo upload is missing the Swagger multipart form.");
    count++;
    foreach (var (path, method) in new[] { ("/api/yetki/ogrenci", "get"), ("/api/yetki/yonetici", "get"), ("/api/profil", "get"), ("/api/profil", "put"), ("/api/auth/cikis", "post") })
    {
        if (!paths.GetProperty(path).GetProperty(method).GetProperty("security")[0].TryGetProperty("Bearer", out _))
            throw new Exception("Protected operation missing Swagger authorization.");
        count++;
    }
    foreach (var (path, method) in new[] { ("/api/durum", "get"), ("/api/ornek/ilanlar", "get"), ("/api/auth/giris", "post"), ("/api/auth/kayit", "post"), ("/api/auth/yenile", "post") })
    {
        if (paths.GetProperty(path).GetProperty(method).TryGetProperty("security", out var security) && security.GetArrayLength() > 0)
            throw new Exception("Public operation unexpectedly requires Swagger authorization.");
        count++;
    }
    Console.WriteLine($"PASS: {count} HTTP authorization/OpenAPI checks (401/403/200/503, role changes, bootstrap, Cookie/Bearer separation, Bearer security).");
}
finally { await app.StopAsync(); }

sealed class TestRoleStore : IProfileRoleReader
{
    public static readonly Guid StudentId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public static readonly Guid AdminId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    public bool Unavailable;
    public string AdminRole = AppRoles.Administrator;
    public Task<string?> ReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (Unavailable) throw new TimeoutException("Test role store unavailable.");
        string? role = userId == StudentId ? AppRoles.Student : userId == AdminId ? AdminRole :
            userId == Guid.Parse("44444444-4444-4444-8444-444444444444") ? "Root" : null;
        return Task.FromResult(role);
    }
}
sealed class TestAuthTransport : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = request.Headers.Authorization?.Parameter;
        if (token == "auth-unavailable") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var id = token switch
        {
            "student" => TestRoleStore.StudentId,
            "admin" => TestRoleStore.AdminId,
            "missing-profile" => Guid.Parse("33333333-3333-4333-8333-333333333333"),
            "unknown-role" => Guid.Parse("44444444-4444-4444-8444-444444444444"),
            _ => Guid.Empty
        };
        if (id == Guid.Empty) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        // Even a claimed administrator role in Supabase metadata cannot override Profiller.Rol.
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            { id, email = "test@example.com", user_metadata = new { role = AppRoles.Administrator } }), Encoding.UTF8, "application/json")
        });
    }
}
