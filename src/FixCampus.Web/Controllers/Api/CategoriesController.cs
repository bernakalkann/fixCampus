using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Data;
using FixCampus.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FixCampus.Web.Controllers.Api;

[ApiController, Route("api/kategoriler"), Authorize(Policy = AppPolicies.StudentAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CategoriesController(FixCampusDbContext db) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("İlan formunda kullanılacak kategori kimliklerini ve türlerini listeler.")]
    [ProducesResponseType<List<CategoryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List([FromQuery] string? tur = null, CancellationToken ct = default)
    {
        var query = db.Kategoriler.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tur))
        {
            var normalizedTur = NormalizeListingType(tur);
            if (normalizedTur is null)
                return BadRequest(new { message = "Kategori türü Sosyal, Kayip veya Buluntu olmalıdır." });
            query = query.Where(x => x.Tur == normalizedTur);
        }

        return Ok(await query
            .OrderBy(x => x.Tur).ThenBy(x => x.Ad)
            .Select(x => new CategoryResponse(x.Id, x.Ad, x.Tur)).ToListAsync(ct));
    }

    [HttpPost, Authorize(Policy = AppPolicies.AdministratorAccess)]
    [EndpointSummary("Yeni ilan kategorisi oluşturur; yalnızca yöneticiler kullanabilir.")]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(SaveCategoryRequest request, CancellationToken ct)
    {
        var trimmedAd = request.Ad.Trim();
        if (await ExistsAsync(trimmedAd, request.Tur, excludeId: null, ct))
            return Conflict(new { message = "Bu türde aynı adlı bir kategori zaten var." });

        var category = new Kategori { Ad = trimmedAd, Tur = request.Tur };
        db.Kategoriler.Add(category);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Conflict(new { message = "Bu türde aynı adlı bir kategori zaten var." });
        }
        return StatusCode(StatusCodes.Status201Created,
            new CategoryResponse(category.Id, category.Ad, category.Tur));
    }

    [HttpPut("{id:guid}"), Authorize(Policy = AppPolicies.AdministratorAccess)]
    [EndpointSummary("Kategori adını veya türünü günceller; yalnızca yöneticiler kullanabilir.")]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, SaveCategoryRequest request, CancellationToken ct)
    {
        var category = await db.Kategoriler.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (category is null) return NotFound(new { message = "Kategori bulunamadı." });

        if (category.Tur != request.Tur && await db.Ilanlar.AnyAsync(x => x.KategoriId == id, ct))
            return Conflict(new { message = "İlanı bulunan kategorinin türü değiştirilemez." });

        var trimmedAd = request.Ad.Trim();
        if (await ExistsAsync(trimmedAd, request.Tur, excludeId: id, ct))
            return Conflict(new { message = "Bu türde aynı adlı bir kategori zaten var." });

        category.Ad = trimmedAd;
        category.Tur = request.Tur;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Conflict(new { message = "Bu türde aynı adlı bir kategori zaten var." });
        }
        return Ok(new CategoryResponse(category.Id, category.Ad, category.Tur));
    }

    [HttpDelete("{id:guid}"), Authorize(Policy = AppPolicies.AdministratorAccess)]
    [EndpointSummary("Kullanılmayan kategoriyi siler; yalnızca yöneticiler kullanabilir.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var category = await db.Kategoriler.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (category is null) return NotFound(new { message = "Kategori bulunamadı." });
        if (await db.Ilanlar.AnyAsync(x => x.KategoriId == id, ct))
            return Conflict(new { message = "İlanı bulunan kategori silinemez." });

        db.Kategoriler.Remove(category);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            return Conflict(new { message = "İlanı bulunan kategori silinemez." });
        }
        return NoContent();
    }

    public static string? NormalizeListingType(string? tur) => tur?.Trim() switch
    {
        var value when string.Equals(value, "Sosyal", StringComparison.OrdinalIgnoreCase) => "Sosyal",
        var value when string.Equals(value, "Kayip", StringComparison.OrdinalIgnoreCase) => "Kayip",
        var value when string.Equals(value, "Buluntu", StringComparison.OrdinalIgnoreCase) => "Buluntu",
        _ => null
    };

    public static string NormalizeCategoryName(string ad) =>
        ad.Trim()
            .Replace("İ", "i", StringComparison.Ordinal)
            .Replace("I", "ı", StringComparison.Ordinal)
            .ToLowerInvariant();

    private Task<bool> ExistsAsync(string ad, string tur, Guid? excludeId, CancellationToken ct)
    {
        var normalized = NormalizeCategoryName(ad);
        var query = db.Kategoriler.AsNoTracking().Where(x => x.Tur == tur);
        if (excludeId.HasValue) query = query.Where(x => x.Id != excludeId.Value);
        return query.AnyAsync(
            x => x.Ad.Replace("İ", "i").Replace("I", "ı").ToLower() == normalized, ct);
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
