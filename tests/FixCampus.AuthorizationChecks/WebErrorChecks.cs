using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class WebErrorChecks
{
    public static async Task RunAsync(HttpClient http, string studentCookie)
    {
        async Task<string> CheckAsync(HttpRequestMessage request, int status, string text, bool json = false)
        {
            using var response = await http.SendAsync(request);
            var body = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            var type = response.Content.Headers.ContentType?.MediaType;
            if (json)
            {
                using var doc = JsonDocument.Parse(body);
                if (type != "application/problem+json" || doc.RootElement.GetProperty("status").GetInt32() != status)
                    throw new Exception($"Invalid error contract for {request.RequestUri}.");
                body = doc.RootElement.GetProperty("message").GetString()!;
            }
            if ((int)response.StatusCode != status || !body.Contains(text) || body.Contains("internal-only") ||
                (!json && type != "text/html"))
                throw new Exception($"{request.RequestUri}: expected {status} with {text}, got {(int)response.StatusCode} ({type}).");
            return body;
        }

        await CheckAsync(new(HttpMethod.Get, "/missing"), 404, "Sayfa bulunamadı");
        await CheckAsync(new(HttpMethod.Get, "/Account/AccessDenied"), 403, "Erişim izniniz yok");
        await CheckAsync(new(HttpMethod.Get, "/web-failure"), 503, "Tekrar dene");
        await CheckAsync(new(HttpMethod.Get, "/api/failure"), 500, "Biraz sonra", json: true);
        await CheckAsync(new(HttpMethod.Get, "/api/missing"), 404, "Güncel ilanları", json: true);
        await CheckAsync(new(HttpMethod.Get, "/Ilanlar/Kategoriler"), 401, "giriş", json: true);
        await CheckAsync(new(HttpMethod.Post, "/Ilanlar/Sil/" + Guid.NewGuid()), 401, "Giriş yap");
        await CheckAsync(new(HttpMethod.Post, "/Account/Login"), 400, "Formun süresi");
        var login = await CheckAsync(new(HttpMethod.Get, "/Account/Login?returnUrl=https://untrusted.example"), 200, "Giriş");
        if (login.Contains("untrusted.example")) throw new Exception("External login return URL reflected in the form.");

        using var form = await http.GetAsync("/Account/ForgotPassword");
        using var recovery = PostForm("/Account/ForgotPassword", await form.Content.ReadAsStringAsync(), form,
            new() { ["Email"] = "student@example.com" });
        await CheckAsync(recovery, 503, "Hesap hizmetine");
        using var denied = new HttpRequestMessage(HttpMethod.Post, "/Admin/AddCategory");
        denied.Headers.Add("Cookie", studentCookie);
        await CheckAsync(denied, 403, "yetkisi yeterli");
        using var categories = new HttpRequestMessage(HttpMethod.Get, "/Ilanlar/Kategoriler?tur=Kayip");
        categories.Headers.Add("Cookie", studentCookie);
        await CheckAsync(categories, 503, "tekrar deneyin", json: true);
        using var create = new HttpRequestMessage(HttpMethod.Get, "/Ilanlar/Yeni?tur=Kayip");
        create.Headers.Add("Cookie", studentCookie);
        var createHtml = await CheckAsync(create, 503, "Kategoriler yüklenemedi");
        if (!Regex.IsMatch(createHtml, """<select[^>]+id="kategoriSelect"[^>]+disabled""") ||
            !Regex.IsMatch(createHtml, """<button type="submit"[^>]+disabled""") ||
            !createHtml.Contains("Kategorileri tekrar yükle"))
            throw new Exception("Cannot submit a listing until categories are available.");
        Console.WriteLine("PASS: Web session, form, missing route, connection and JSON error flows.");
    }

    private static HttpRequestMessage PostForm(string path, string html, HttpResponseMessage response,
        Dictionary<string, string> fields)
    {
        var token = Regex.Match(html, """name="__RequestVerificationToken"[^>]*value="([^"]+)"[^>]*>""");
        if (!token.Success) throw new Exception("Missing antiforgery token.");
        fields["__RequestVerificationToken"] = token.Groups[1].Value;
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) };
        var cookie = response.Headers.GetValues("Set-Cookie").Single(x => x.Contains("Antiforgery")).Split(';')[0];
        request.Headers.Add("Cookie", cookie);
        return request;
    }
}

public class UnavailableListings : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        throw new TimeoutException("internal-only");
}
