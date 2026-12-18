using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using FixCampus.Web.Auth;
using FixCampus.Web.Authorization;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Account;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers;

public class AccountController : Controller
{
    private readonly SupabaseAuthClient _authClient;
    private readonly FixCampusDbContext _db;
    private readonly IProfileRoleReader _roleReader;
    private readonly ILogger<AccountController> _logger;
    private readonly IConfiguration _configuration;
    private readonly bool _offlineDemo;

    public AccountController(
        SupabaseAuthClient authClient,
        FixCampusDbContext db,
        IProfileRoleReader roleReader,
        ILogger<AccountController> logger,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        _authClient = authClient;
        _db = db;
        _roleReader = roleReader;
        _logger = logger;
        _configuration = configuration;
        _offlineDemo = SupabaseAuthClient.CanUseOfflineDemo(environment, configuration);
    }

    private bool HasDatabaseConfigured()
    {
        try
        {
            return !string.IsNullOrWhiteSpace(_configuration.GetConnectionString("Supabase")) &&
                   _db.Database.ProviderName != null;
        }
        catch
        {
            return false;
        }
    }

    // ==========================================
    // GİRİŞ YAP (LOGIN)
    // ==========================================

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(GetSafeReturnUrl(returnUrl));
        }

        returnUrl = LocalReturnUrl(returnUrl);
        ViewData["ReturnUrl"] = returnUrl;
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        model.ReturnUrl = LocalReturnUrl(model.ReturnUrl);
        ViewData["ReturnUrl"] = model.ReturnUrl;

        if (!ModelState.IsValid)
        {
            return FormError(model);
        }

        var input = model.EmailOrStudentNo.Trim();
        string email;
        string studentNo = "";

        // Öğrenci numarası (8 haneli) girildiyse kurumsal öğrenci e-postasına dönüştür
        if (Regex.IsMatch(input, @"^\d{8}$"))
        {
            studentNo = input;
            email = $"{input}@ogrenci.ankara.edu.tr";
        }
        else if (input.Contains('@'))
        {
            email = input;
            var prefix = input.Split('@')[0];
            if (Regex.IsMatch(prefix, @"^\d{8}$"))
            {
                studentNo = prefix;
            }
        }
        else if (string.Equals(model.UserType, "admin", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(input, "admin", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(input, "yonetici", StringComparison.OrdinalIgnoreCase))
        {
            email = _configuration["AdminSettings:Email"] ?? "admin@ankara.edu.tr";
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Lütfen geçerli bir üniversite e-posta adresi veya 8 haneli öğrenci numaranızı giriniz.");
            return FormError(model);
        }

        if (_offlineDemo)
        {
            return await HandleDevelopmentLogin(model, email, studentNo);
        }

        // Supabase Auth doğrulama (token?grant_type=password)
        HttpResponseMessage response;
        try
        {
            response = await _authClient.SendAsync(
                HttpMethod.Post,
                "token?grant_type=password",
                new { email, password = model.Password },
                ct: HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Supabase kimlik doğrulama servisine bağlanılamadı.");
            return ServiceError(model);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is 408 or 429 or >= 500)
                    return ServiceError(model, response.StatusCode);
                var errorMessage = "E-posta veya şifre hatalı. Lütfen bilgilerinizi kontrol ediniz.";
                try
                {
                    var errorJson = await SupabaseAuthClient.ReadAsync(response, HttpContext.RequestAborted);
                    if (errorJson.TryGetProperty("error_description", out var desc) && !string.IsNullOrWhiteSpace(desc.GetString()))
                    {
                        var descStr = desc.GetString()!;
                        if (descStr.Contains("Email not confirmed", StringComparison.OrdinalIgnoreCase))
                        {
                            errorMessage = "E-posta adresiniz henüz onaylanmamış. Lütfen e-postanıza gelen doğrulama bağlantısına tıklayın.";
                        }
                    }
                    else if (errorJson.TryGetProperty("msg", out var msg) && !string.IsNullOrWhiteSpace(msg.GetString()))
                    {
                        var msgStr = msg.GetString()!;
                        if (msgStr.Contains("Email not confirmed", StringComparison.OrdinalIgnoreCase))
                        {
                            errorMessage = "E-posta adresiniz henüz onaylanmamış. Lütfen e-postanıza gelen doğrulama bağlantısına tıklayın.";
                        }
                    }
                }
                catch
                {
                    // Fallback to standard error message
                }

                _logger.LogWarning("Başarısız giriş denemesi: {Email} (Status: {StatusCode})", email, (int)response.StatusCode);
                ModelState.AddModelError(string.Empty, errorMessage);
                return FormError(model);
            }

            var session = await ReadSessionAsync(response);
            if (session is null || string.IsNullOrWhiteSpace(session.AccessToken))
                return ServiceError(model);

            var userId = session.Id;
            var userEmail = session.Email ?? email;
            var fullName = session.FullName ?? "";
            var accessToken = session.AccessToken;
            var refreshToken = session.RefreshToken;
            var expiresIn = session.ExpiresIn;
            string? memberSince = null;

            if (HasDatabaseConfigured())
            {
                try
                {
                    var profile = await _db.Profiller.AsNoTracking().SingleOrDefaultAsync(p => p.Id == userId, HttpContext.RequestAborted);
                    if (profile != null)
                    {
                        memberSince = FormatMembership(profile.OlusturulmaTarihi);
                        if (!string.IsNullOrWhiteSpace(profile.AdSoyad))
                        {
                            fullName = profile.AdSoyad;
                        }
                    }
                    else
                    {
                        // İlk kez giriş yapıyorsa profil tablosunda satır oluştur
                        if (string.IsNullOrWhiteSpace(fullName))
                        {
                            fullName = userEmail.Split('@')[0];
                        }

                        await _db.Database.ExecuteSqlInterpolatedAsync($"""
                            INSERT INTO "Profiller" ("Id", "AdSoyad", "Rol", "OlusturulmaTarihi")
                            VALUES ({userId}, {fullName}, 'Ogrenci', {DateTimeOffset.UtcNow})
                            ON CONFLICT ("Id") DO NOTHING
                        """, HttpContext.RequestAborted);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Veritabanından profil bilgisi alınamadı veya kaydedilemedi.");
                }
            }

            if (string.IsNullOrWhiteSpace(fullName))
            {
                fullName = userEmail.Split('@')[0];
            }

            // Read after profile creation; never start a session with an unverified role.
            string? role;
            try
            {
                role = await _roleReader.ReadAsync(userId, HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                (ex is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested))
            {
                _logger.LogWarning("Giriş sırasında kullanıcı rolü doğrulanamadı.");
                return ServiceError(model);
            }
            if (role is not (AppRoles.Student or AppRoles.Administrator))
            {
                ModelState.AddModelError(string.Empty, "Hesabınızın erişim yetkisi bulunamadı. Yöneticinizle iletişime geçin.");
                return FormError(model, StatusCodes.Status403Forbidden);
            }

            // Yönetici sekmesinden giriş yapıldıysa rol kontrolü:
            // Sadece DB'deki rolü 'Yonetici' olan kullanıcılar yönetici sekmesinden giriş yapabilir veya panele erişebilir.
            if (string.Equals(model.UserType, "admin", StringComparison.OrdinalIgnoreCase) && role != AppRoles.Administrator)
            {
                _logger.LogWarning("Yetkisiz yönetici girişi denemesi: {Email} (Rol: {Role})", userEmail, role);
                ModelState.AddModelError(string.Empty, "Bu hesabın yönetici yetkisi bulunmamaktadır. Lütfen Öğrenci Girişi sekmesini kullanınız.");
                return FormError(model, StatusCodes.Status403Forbidden);
            }

            // Claims listesi (Gerçek Supabase UUID kullanılır, Guid.NewGuid ASLA kullanılmaz)
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId.ToString()),
                new(ClaimTypes.Name, fullName),
                new(ClaimTypes.Email, userEmail),
                new(ClaimTypes.Role, role)
            };
            if (memberSince is not null) claims.Add(new Claim("MemberSince", memberSince));
            if (!string.IsNullOrEmpty(studentNo))
            {
                claims.Add(new Claim("StudentNo", studentNo));
            }

            var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var authProperties = new AuthenticationProperties
            {
                IsPersistent = model.RememberMe,
                ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn)
            };

            // Supabase erişim ve yenileme token'larını korumalı çerez özelliklerinde sakla
            var tokens = new List<AuthenticationToken>
            {
                new() { Name = "access_token", Value = accessToken }
            };
            if (!string.IsNullOrEmpty(refreshToken))
            {
                tokens.Add(new() { Name = "refresh_token", Value = refreshToken });
            }
            authProperties.StoreTokens(tokens);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(claimsIdentity),
                authProperties);

            _logger.LogInformation("Kullanıcı Supabase ile başarıyla giriş yaptı: {Email} ({Role})", userEmail, role);
            TempData["SuccessMessage"] = $"Hoş geldiniz, {fullName}! Başarıyla giriş yaptınız.";

            if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl) && model.ReturnUrl != "/")
            {
                return LocalRedirect(model.ReturnUrl);
            }

            if (role == AppRoles.Administrator)
            {
                return RedirectToAction("Index", "Admin");
            }

            return RedirectToAction("Index", "Home");
        }
    }

    // ==========================================
    // KAYIT OL (REGISTER)
    // ==========================================

    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Profile");
        }

        return View(new RegisterViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return FormError(model);
        }

        var trimmedName = model.FullName.Trim();
        if (trimmedName.Length < 2)
        {
            ModelState.AddModelError(nameof(model.FullName), "Ad soyad en az 2 karakter olmalıdır.");
            return FormError(model);
        }

        var email = model.Email.Trim().ToLowerInvariant();
        var password = model.Password;

        if (_offlineDemo)
        {
            return await HandleDevelopmentRegister(model, email, trimmedName);
        }

        // Supabase signup çağrısı
        HttpResponseMessage response;
        try
        {
            response = await _authClient.SendAsync(
                HttpMethod.Post,
                "signup",
                new
                {
                    email,
                    password,
                    data = new { ad_soyad = trimmedName }
                },
                ct: HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Supabase kayıt servisine bağlanılamadı.");
            return ServiceError(model);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is 408 or 429 or >= 500)
                    return ServiceError(model, response.StatusCode);
                var code = "auth_request_failed";
                try
                {
                    var error = await SupabaseAuthClient.ReadAsync(response, HttpContext.RequestAborted);
                    if (error.TryGetProperty("error_code", out var value) && value.ValueKind == JsonValueKind.String)
                    {
                        var candidate = value.GetString();
                        if (candidate is { Length: > 0 and <= 80 } &&
                            candidate.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) code = candidate;
                    }
                    else if (error.TryGetProperty("msg", out var msgVal))
                    {
                        var msgStr = msgVal.GetString();
                        if (msgStr?.Contains("already registered", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            code = "user_already_exists";
                        }
                    }
                }
                catch { }

                var message = code switch
                {
                    "weak_password" => "Parola Supabase parola kurallarını karşılamıyor (en az 6 karakter olmalıdır).",
                    "email_address_invalid" => "E-posta adresi geçersiz.",
                    "email_address_not_authorized" => "Bu e-posta adresiyle kayıt yapılmasına izin verilmiyor.",
                    "signup_disabled" => "Supabase üzerinde yeni kullanıcı kaydı kapalı.",
                    "email_provider_disabled" => "Supabase e-posta ile giriş sağlayıcısı kapalı.",
                    "over_email_send_rate_limit" => "E-posta gönderim sınırına ulaşıldı. Lütfen bir süre sonra tekrar deneyiniz.",
                    "over_request_rate_limit" => "Çok fazla istek gönderildi. Bir süre sonra tekrar deneyin.",
                    "user_already_exists" => "Bu e-posta adresi ile zaten kayıtlı bir hesap bulunmaktadır.",
                    _ => "Kayıt işlemi tamamlanamadı. Bilgilerinizi kontrol edip tekrar deneyiniz."
                };

                ModelState.AddModelError(string.Empty, message);
                return FormError(model);
            }

            var session = await ReadSessionAsync(response);
            if (session is null) return ServiceError(model);
            var userId = session.Id;
            var accessToken = session.AccessToken;
            var refreshToken = session.RefreshToken;
            var expiresIn = session.ExpiresIn;

            // Veritabanına öğrenci profilini ekle
            if (HasDatabaseConfigured())
            {
                try
                {
                    await _db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "Profiller" ("Id", "AdSoyad", "Rol", "OlusturulmaTarihi")
                        VALUES ({userId}, {trimmedName}, 'Ogrenci', {DateTimeOffset.UtcNow})
                        ON CONFLICT ("Id") DO UPDATE SET "AdSoyad" = EXCLUDED."AdSoyad"
                    """, HttpContext.RequestAborted);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Kayıt sonrası veritabanı profili eklenemedi.");
                }
            }

            // Eğer Supabase otomatik oturum açıp token döndürdüyse doğrudan giriş yaptır
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, userId.ToString()),
                    new(ClaimTypes.Name, trimmedName),
                    new(ClaimTypes.Email, email),
                    new(ClaimTypes.Role, AppRoles.Student)
                };
                if (!string.IsNullOrEmpty(model.StudentNo))
                {
                    claims.Add(new Claim("StudentNo", model.StudentNo.Trim()));
                }

                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                var authProperties = new AuthenticationProperties
                {
                    IsPersistent = true,
                    ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn)
                };

                var tokens = new List<AuthenticationToken>
                {
                    new() { Name = "access_token", Value = accessToken }
                };
                if (!string.IsNullOrEmpty(refreshToken))
                {
                    tokens.Add(new() { Name = "refresh_token", Value = refreshToken });
                }
                authProperties.StoreTokens(tokens);

                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(claimsIdentity),
                    authProperties);

                _logger.LogInformation("Yeni öğrenci kaydı oluşturuldu ve oturum açıldı: {Email}", email);
                TempData["SuccessMessage"] = $"Tebrikler {trimmedName}! Kampüs hesabınız başarıyla oluşturuldu.";
                return RedirectToAction("Profile");
            }

            _logger.LogInformation("Yeni kullanıcı kaydı oluşturuldu (onay bekleniyor): {Email}", email);
            TempData["SuccessMessage"] = "Kaydınız başarıyla oluşturuldu. E-posta adresinize gönderilen bağlantıyı onayladıktan sonra giriş yapabilirsiniz.";
            return RedirectToAction("Login");
        }
    }

    // ==========================================
    // PROFİL SAYFASI (PROFILE)
    // ==========================================

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(idStr, out var userId))
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login");
        }

        var model = new ProfileViewModel
        {
            FullName = User.Identity?.Name ?? "",
            StatusMessage = TempData["SuccessMessage"]?.ToString()
        };
        await PopulateProfileAsync(model, userId, editing: false);
        return View(model);
    }

    private static string FormatMembership(DateTimeOffset date) =>
        date.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("tr-TR"));

    private async Task PopulateProfileAsync(ProfileViewModel model, Guid userId, bool editing)
    {
        model.Id = userId;
        model.Email = User.FindFirstValue(ClaimTypes.Email) ?? "";
        model.Role = User.FindFirstValue(ClaimTypes.Role) ?? AppRoles.Student;
        model.StudentNo = User.FindFirstValue("StudentNo") ?? "";
        if (string.IsNullOrWhiteSpace(model.StudentNo) && model.Email.IndexOf('@') == 8 &&
            model.Email[..8].All(char.IsAsciiDigit))
            model.StudentNo = model.Email[..8];

        // A verified cookie can still supply the date when the profile store is down.
        var memberSince = User.FindFirstValue("MemberSince");
        if (HasDatabaseConfigured())
        {
            try
            {
                if (!editing || memberSince is null)
                {
                    var profile = await _db.Profiller.AsNoTracking().SingleOrDefaultAsync(p => p.Id == userId, HttpContext.RequestAborted);
                    if (profile != null)
                    {
                        if (!editing) model.FullName = profile.AdSoyad;
                        model.Role = profile.Rol;
                        memberSince = FormatMembership(profile.OlusturulmaTarihi);
                    }
                }

                var now = DateTimeOffset.UtcNow;
                model.ActiveListingsCount = await _db.Ilanlar.AsNoTracking()
                    .CountAsync(x => x.SahipId == userId && x.Durum == "Aktif"
                        && (x.Tur != "Sosyal" || (x.BulusmaTarihi.HasValue && x.BulusmaTarihi.Value > now)),
                        HttpContext.RequestAborted);
                model.JoinedMeetupsCount = await _db.Katilimlar.AsNoTracking()
                    .CountAsync(x => x.ProfilId == userId && x.Ilan.Durum == "Aktif"
                        && x.Ilan.Tur == "Sosyal" && x.Ilan.BulusmaTarihi.HasValue && x.Ilan.BulusmaTarihi.Value > now,
                        HttpContext.RequestAborted);
                model.SolvedLostFoundCount = await _db.Ilanlar.AsNoTracking()
                    .CountAsync(x => x.SahipId == userId && x.Durum == "Cozuldu"
                        && (x.Tur == "Kayip" || x.Tur == "Buluntu"),
                        HttpContext.RequestAborted);
            }
            catch (Exception ex) when (!HttpContext.RequestAborted.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Profil bilgisi veritabanından çekilemedi.");
            }
        }
        model.MemberSince = memberSince ?? "Şu anda görüntülenemiyor";
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile([Bind(nameof(ProfileViewModel.FullName))] ProfileViewModel model)
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(idStr, out var userId))
        {
            return RedirectToAction("Login");
        }

        await PopulateProfileAsync(model, userId, editing: true);
        if (!ModelState.IsValid)
        {
            return FormError(model);
        }

        var trimmedName = model.FullName.Trim();
        if (trimmedName.Length < 2)
        {
            ModelState.AddModelError(nameof(model.FullName), "Ad soyad en az 2 karakter olmalıdır.");
            return FormError(model);
        }

        // 1. Veritabanına yaz (Atomic upsert, var olan rol asla değişmez)
        if (HasDatabaseConfigured())
        {
            try
            {
                await _db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "Profiller" ("Id", "AdSoyad", "Rol", "OlusturulmaTarihi")
                    VALUES ({userId}, {trimmedName}, 'Ogrenci', {DateTimeOffset.UtcNow})
                    ON CONFLICT ("Id") DO UPDATE SET "AdSoyad" = EXCLUDED."AdSoyad"
                """, HttpContext.RequestAborted);
            }
            catch (Exception ex) when (!HttpContext.RequestAborted.IsCancellationRequested)
            {
                _logger.LogError(ex, "Veritabanına profil adı kaydedilemedi.");
                ModelState.AddModelError(string.Empty, "Profil kaydedilemedi. Bağlantınızı kontrol edip tekrar deneyin.");
                return FormError(model, StatusCodes.Status503ServiceUnavailable);
            }
        }

        else if (!_offlineDemo)
        {
            return ServiceError(model);
        }

        // 2. Supabase Auth user_metadata'yı güncelle (Bearer access token ile)
        var accessToken = await HttpContext.GetTokenAsync("access_token");
        var syncFailed = false;
        if (!_offlineDemo && !string.IsNullOrEmpty(accessToken))
        {
            try
            {
                using var response = await _authClient.SendAsync(
                    HttpMethod.Put,
                    "user",
                    new { data = new { ad_soyad = trimmedName } },
                    token: accessToken,
                    ct: HttpContext.RequestAborted);
                syncFailed = !response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                syncFailed = true;
                _logger.LogWarning(ex, "Supabase kullanıcı metadata güncellemesi başarısız oldu.");
            }
        }

        // 3. MVC çerezindeki AdSoyad claim'ini yenile
        var currentEmail = User.FindFirstValue(ClaimTypes.Email) ?? model.Email;
        var currentRole = User.FindFirstValue(ClaimTypes.Role) ?? model.Role;
        var currentStudentNo = User.FindFirstValue("StudentNo") ?? model.StudentNo;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, trimmedName),
            new(ClaimTypes.Email, currentEmail),
            new(ClaimTypes.Role, currentRole)
        };
        if (User.FindFirstValue("MemberSince") is string memberSince)
            claims.Add(new Claim("MemberSince", memberSince));
        if (!string.IsNullOrEmpty(currentStudentNo))
        {
            claims.Add(new Claim("StudentNo", currentStudentNo));
        }

        var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var authResult = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var authProperties = authResult.Properties ?? new AuthenticationProperties();

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(claimsIdentity),
            authProperties);

        if (syncFailed)
            TempData["ProfileWarning"] = "Adınız profilinize kaydedildi. Hesap hizmetiyle eşitlemek için biraz sonra tekrar kaydedin.";
        else
            TempData["SuccessMessage"] = "Profil bilgileriniz başarıyla güncellendi.";
        return RedirectToAction("Profile");
    }

    // ==========================================
    // ŞİFREMİ UNUTTUM (FORGOT PASSWORD)
    // ==========================================

    [HttpGet]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return FormError(model);
        }

        try
        {
            using var response = await _authClient.SendAsync(
                HttpMethod.Post,
                "recover",
                new { email = model.Email.Trim() },
                ct: HttpContext.RequestAborted);
            if (!response.IsSuccessStatusCode)
                return ServiceError(model, response.StatusCode);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Supabase şifre sıfırlama talebi gönderilemedi.");
            return ServiceError(model);
        }

        TempData["SuccessMessage"] = "Bu adres kayıtlıysa şifre sıfırlama bağlantısı gönderilecektir. Gelen kutunuzu kontrol edin.";
        return RedirectToAction("Login");
    }

    // ==========================================
    // ÇIKIŞ YAP (LOGOUT)
    // ==========================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        // Supabase tarafında oturumu kapat (Bearer access token ile)
        var accessToken = await HttpContext.GetTokenAsync("access_token");
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            try
            {
                using var response = await _authClient.SendAsync(
                    HttpMethod.Post,
                    "logout?scope=local",
                    token: accessToken,
                    ct: HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Supabase oturum sonlandırma sırasında hata.");
            }
        }

        // MVC çerez oturumunu temizle
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["InfoMessage"] = "Güvenli bir şekilde oturumunuz kapatıldı.";
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public async Task<IActionResult> LogoutGet()
    {
        return await Logout();
    }

    // ==========================================
    // YETKİSİZ ERİŞİM (ACCESS DENIED)
    // ==========================================

    [HttpGet]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    // ==========================================
    // YARDIMCI METODLAR
    // ==========================================

    private ViewResult FormError(object model, int status = StatusCodes.Status400BadRequest)
    {
        Response.StatusCode = status;
        return View(model);
    }

    private ViewResult ServiceError(object model, System.Net.HttpStatusCode? status = null)
    {
        var limited = status == System.Net.HttpStatusCode.TooManyRequests;
        ModelState.AddModelError(string.Empty, limited
            ? "Çok fazla istek gönderildi. Bir süre bekleyip tekrar deneyin."
            : "Hesap hizmetine şu anda ulaşılamıyor. Bağlantınızı kontrol edip biraz sonra tekrar deneyin.");
        return FormError(model, limited ? StatusCodes.Status429TooManyRequests : StatusCodes.Status503ServiceUnavailable);
    }

    private sealed record SessionInfo(Guid Id, string? Email, string? FullName, string? AccessToken,
        string? RefreshToken, int ExpiresIn);

    // Signup can return the user directly when email confirmation is pending.
    private async Task<SessionInfo?> ReadSessionAsync(HttpResponseMessage response)
    {
        static string? Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        try
        {
            var data = await SupabaseAuthClient.ReadAsync(response, HttpContext.RequestAborted);
            if (data.ValueKind != JsonValueKind.Object) return null;
            var user = data.TryGetProperty("user", out var nested) ? nested : data;
            if (!Guid.TryParse(Text(user, "id"), out var id) || id == Guid.Empty) return null;
            var fullName = user.TryGetProperty("user_metadata", out var metadata) ? Text(metadata, "ad_soyad")?.Trim() : null;
            var seconds = 3600;
            if (data.TryGetProperty("expires_in", out var expiry) &&
                (expiry.ValueKind != JsonValueKind.Number || !expiry.TryGetInt32(out seconds) || seconds <= 0))
                return null;
            return new(id, Text(user, "email"), fullName, Text(data, "access_token"), Text(data, "refresh_token"), seconds);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string? LocalReturnUrl(string? returnUrl)
    {
        if (Url.IsLocalUrl(returnUrl)) return returnUrl;
        // The hidden input prefers the attempted value in ModelState over the sanitized model.
        ModelState.Remove(nameof(LoginViewModel.ReturnUrl));
        return null;
    }

    private string GetSafeReturnUrl(string? returnUrl) =>
        LocalReturnUrl(returnUrl) ?? Url.Action("Index", "Home") ?? "/";

    // ==========================================
    // YEREL GELİŞTİRME GİRİŞ / KAYIT METODLARI
    // ==========================================

    private async Task<IActionResult> HandleDevelopmentLogin(LoginViewModel model, string email, string studentNo)
    {
        var input = model.EmailOrStudentNo.Trim();
        var configuredEmail = _configuration["AdminSettings:Email"] ?? "admin@ankara.edu.tr";
        var allowedPasswords = (_configuration["AdminSettings:AllowedPasswords"] ?? "admin;admin123;123456;CampusAdmin#2026;yonetici")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var isAdminMode = string.Equals(model.UserType, "admin", StringComparison.OrdinalIgnoreCase) ||
                          input.Equals("admin", StringComparison.OrdinalIgnoreCase) ||
                          input.Equals("yonetici", StringComparison.OrdinalIgnoreCase) ||
                          input.Equals(configuredEmail, StringComparison.OrdinalIgnoreCase);

        string fullName;
        string role;
        Guid userId;

        if (isAdminMode)
        {
            if (!allowedPasswords.Contains(model.Password) && model.Password != "admin" && model.Password != "admin123")
            {
                ModelState.AddModelError(string.Empty, "Geçersiz yönetici şifresi! Geliştirme modu için 'admin' veya 'admin123' kullanabilirsiniz.");
                return FormError(model);
            }

            role = AppRoles.Administrator;
            fullName = _configuration["AdminSettings:FullName"] ?? "Kampüs Sistem Yöneticisi";
            userId = Guid.Parse("99999999-9999-9999-9999-999999999999");
            email = input.Contains('@') ? input : configuredEmail;
        }
        else
        {
            if (model.Password.Length < 6)
            {
                ModelState.AddModelError(string.Empty, "Geçersiz şifre! Şifreniz en az 6 karakter olmalıdır.");
                return FormError(model);
            }

            role = AppRoles.Student;
            if (input == "22290455" || input.StartsWith("22290455@"))
            {
                fullName = "Berke Mahmut Acar";
                studentNo = "22290455";
                email = "22290455@ogrenci.ankara.edu.tr";
                userId = Guid.Parse("fdeef191-f6df-4fba-a4e1-d33992eab002");
            }
            else
            {
                var cleanName = email.Split('@')[0].Replace('.', ' ');
                fullName = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(cleanName);
                if (string.IsNullOrWhiteSpace(fullName)) fullName = "Kampüs Öğrencisi";
                userId = Guid.NewGuid();
            }
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, fullName),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Role, role)
        };
        if (!string.IsNullOrEmpty(studentNo))
        {
            claims.Add(new Claim("StudentNo", studentNo));
        }

        var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = model.RememberMe,
            ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7)
        };
        authProperties.StoreTokens(new[]
        {
            new AuthenticationToken { Name = "access_token", Value = role == AppRoles.Administrator ? "dev-admin-access-token" : "dev-student-access-token" }
        });

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(claimsIdentity),
            authProperties);

        _logger.LogInformation("Kullanıcı yerel geliştirme oturumu açtı: {Email} ({Role})", email, role);
        TempData["SuccessMessage"] = $"Hoş geldiniz, {fullName}! Başarıyla giriş yaptınız.";

        if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl) && model.ReturnUrl != "/")
        {
            return LocalRedirect(model.ReturnUrl);
        }

        if (role == AppRoles.Administrator)
        {
            return RedirectToAction("Index", "Admin");
        }

        return RedirectToAction("Index", "Home");
    }

    private async Task<IActionResult> HandleDevelopmentRegister(RegisterViewModel model, string email, string trimmedName)
    {
        var userId = Guid.NewGuid();
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, trimmedName),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Role, AppRoles.Student)
        };
        if (!string.IsNullOrEmpty(model.StudentNo))
        {
            claims.Add(new Claim("StudentNo", model.StudentNo.Trim()));
        }

        var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7)
        };
        authProperties.StoreTokens(new[]
        {
            new AuthenticationToken { Name = "access_token", Value = "dev-student-access-token" }
        });

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(claimsIdentity),
            authProperties);

        TempData["SuccessMessage"] = $"Tebrikler {trimmedName}! fixCampus hesabınız başarıyla oluşturuldu ve oturumunuz açıldı.";
        return RedirectToAction("Index", "Home");
    }
}
