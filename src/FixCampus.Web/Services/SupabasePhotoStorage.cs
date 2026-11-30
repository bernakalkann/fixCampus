using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace FixCampus.Web.Services;

public sealed class SupabasePhotoStorage(HttpClient http, IConfiguration configuration)
{
    public async Task UploadAsync(string path, Stream content, string contentType, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, "object", path);
        request.Content = new StreamContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var result = await http.SendAsync(request, ct);
        result.EnsureSuccessStatusCode();
    }

    public async Task<byte[]?> DownloadAsync(string path, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, "object/authenticated", path);
        using var result = await http.SendAsync(request, ct);
        if (result.StatusCode == HttpStatusCode.NotFound)
            return null;

        result.EnsureSuccessStatusCode();
        return await result.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Delete, "object");
        request.Content = JsonContent.Create(new { prefixes = new[] { path } });
        using var result = await http.SendAsync(request, ct);
        result.EnsureSuccessStatusCode();
    }

    private HttpRequestMessage Request(HttpMethod method, string resource, string? path = null)
    {
        var key = configuration["Supabase:StorageSecretKey"];
        if (!Uri.TryCreate(configuration["Supabase:Url"], UriKind.Absolute, out var origin) ||
            origin.Scheme != Uri.UriSchemeHttps || origin.PathAndQuery != "/" ||
            origin.UserInfo.Length != 0 || origin.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Supabase Storage yapılandırması eksik veya geçersiz.");

        var bucket = Uri.EscapeDataString(configuration["Supabase:PhotoBucket"] ?? "ilan-fotograflari");
        var objectPath = path is null ? string.Empty : "/" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        var request = new HttpRequestMessage(method, new Uri(origin, $"/storage/v1/{resource}/{bucket}{objectPath}"));
        request.Headers.Add("apikey", key);
        if (!key.StartsWith("sb_secret_", StringComparison.Ordinal))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        return request;
    }
}
