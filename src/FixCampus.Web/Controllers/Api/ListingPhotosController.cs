using System.Data.Common;
using System.Security.Claims;
using FixCampus.Web.Authorization;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers.Api;

[ApiController, Route("api/ilanlar/{id:guid}/fotograf")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
public sealed class ListingPhotosController(
    FixCampusDbContext db,
    SupabasePhotoStorage storage,
    TimeProvider clock,
    ILogger<ListingPhotosController> logger) : ControllerBase
{
    [HttpGet, Authorize(Policy = AppPolicies.StudentAccess)]
    [EndpointSummary("Görünür kayıp veya buluntu ilanının fotoğrafını getirir.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) => ReadPhotoAsync(id, ct);

    [HttpGet("/Ilanlar/{id:guid}/Fotograf")]
    [Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> GetForWeb(Guid id, CancellationToken ct) => ReadPhotoAsync(id, ct);

    private async Task<IActionResult> ReadPhotoAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var photo = await VisibleLostFound(id).SelectMany(x => x.Fotograflar)
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (photo is null || ListingPhotoFiles.ContentType(id, photo.Id, photo.DosyaYolu) is not { } mime)
                return NotFound();

            var image = await storage.DownloadAsync(photo.DosyaYolu, ct);
            if (image is null) return NotFound();
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(image, mime);
        }
        catch (Exception ex) when (Unavailable(ex, ct))
        {
            return ServiceError(id, ex);
        }
    }

    [HttpPost, Consumes("multipart/form-data"), Authorize(Policy = AppPolicies.StudentAccess)]
    [RequestSizeLimit(ListingPhotoFiles.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ListingPhotoFiles.MaxRequestBytes)]
    [EndpointSummary("İlan sahibi tek bir JPEG, PNG veya WebP fotoğrafı yükler (en fazla 5 MB).")]
    [ProducesResponseType<ListingPhotoResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> Upload(Guid id, IFormFile? dosya, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();

        if (dosya is null || dosya.Length == 0 || Request.Form.Files.Count != 1)
            return BadRequest(new { message = "Tek bir fotoğraf dosyası seçin." });
        if (dosya.Length > ListingPhotoFiles.MaxBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { message = "Fotoğraf en fazla 5 MB olabilir." });

        await using var stream = dosya.OpenReadStream();
        var extension = await ListingPhotoFiles.ReadExtensionAsync(stream, dosya.FileName, dosya.ContentType, ct);
        if (extension is null)
            return StatusCode(StatusCodes.Status415UnsupportedMediaType, new { message = "Geçerli bir JPEG, PNG veya WebP fotoğrafı yükleyin." });

        try
        {
            await using var transaction = await ListingPhotoFiles.BeginWriteAsync(db, id, ct);
            var listing = await VisibleLostFound(id).SingleOrDefaultAsync(ct);
            if (listing is null) return NotFound();
            if (listing.SahipId != userId) return Forbid("Supabase");

            if (await db.IlanFotograflari.AnyAsync(x => x.IlanId == id, ct))
                return Conflict(new { message = "Bu ilana zaten fotoğraf eklendi." });

            var photo = new IlanFotografi { IlanId = id, YuklemeTarihi = clock.GetUtcNow() };
            photo.DosyaYolu = ListingPhotoFiles.Key(id, photo.Id, extension);
            db.IlanFotograflari.Add(photo);
            await db.SaveChangesAsync(ct);

            try
            {
                await storage.UploadAsync(photo.DosyaYolu, stream, ListingPhotoFiles.ContentType(extension)!, ct);
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException)
            {
                // Clean up a possibly completed upload before the uncommitted row is rolled back.
                try { await storage.DeleteAsync(photo.DosyaYolu, CancellationToken.None); }
                catch (Exception cleanup) when (Unavailable(cleanup, CancellationToken.None))
                {
                    logger.LogWarning(cleanup, "Tamamlanmamış fotoğraf yüklemesi temizlenemedi: {Path}", photo.DosyaYolu);
                }
                throw;
            }

            // Keep the object if the commit response is lost. Retrying checks the unique photo row.
            await transaction.CommitAsync(ct);
            return CreatedAtAction(nameof(Get), new { id }, new ListingPhotoResponse(ListingPhotoFiles.Url(id)));
        }
        catch (Exception ex) when (Unavailable(ex, ct))
        {
            return ServiceError(id, ex);
        }
    }

    [HttpDelete, Authorize(Policy = AppPolicies.StudentAccess)]
    [EndpointSummary("Fotoğrafı yalnızca ilan sahibi kaldırır.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();

        try
        {
            await using var transaction = await ListingPhotoFiles.BeginWriteAsync(db, id, ct);
            var listing = await db.Ilanlar.Where(x => x.Id == id && x.Durum != "Gizli")
                .Include(x => x.Fotograflar).SingleOrDefaultAsync(ct);
            if (listing is null) return NotFound();
            if (listing.SahipId != userId) return Forbid("Supabase");

            var photo = listing.Fotograflar.SingleOrDefault();
            if (photo is null) return NoContent();

            db.IlanFotograflari.Remove(photo);
            await db.SaveChangesAsync(ct);
            await ListingPhotoFiles.DeleteIfManagedAsync(storage, photo, ct);

            await transaction.CommitAsync(ct);
            return NoContent();
        }
        catch (Exception ex) when (Unavailable(ex, ct))
        {
            return ServiceError(id, ex);
        }
    }

    private IQueryable<Ilan> VisibleLostFound(Guid id) => db.Ilanlar
        .Where(x => x.Id == id && x.Durum != "Gizli" && (x.Tur == "Kayip" || x.Tur == "Buluntu"));

    private static bool Unavailable(Exception ex, CancellationToken ct) =>
        ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException or HttpRequestException ||
        ex is OperationCanceledException && !ct.IsCancellationRequested;

    private ObjectResult ServiceError(Guid id, Exception ex)
    {
        logger.LogWarning(ex, "İlan fotoğrafı işlemi tamamlanamadı: {ListingId}", id);
        return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Fotoğraf hizmetine şu anda ulaşılamıyor." });
    }
}

public sealed record ListingPhotoResponse(string FotografUrl);
