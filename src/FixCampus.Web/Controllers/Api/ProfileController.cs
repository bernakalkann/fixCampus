using System.Security.Claims;
using FixCampus.Web.Contracts;
using FixCampus.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers.Api;

[ApiController, Authorize(AuthenticationSchemes = "Supabase"), Route("api/profil")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
public sealed class ProfileController(FixCampusDbContext db) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Giriş yapan kullanıcının profil bilgilerini getirir.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!TryUserId(out var id)) return Unauthorized(new { message = "Geçerli kullanıcı oturumu gerekli." });
        var profile = await db.Profiller.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (profile is null) return NotFound(new { message = "Profil bulunamadı. PUT /api/profil ile adınızı kaydedin." });
        return Ok(new { profile.Id, profile.AdSoyad, profile.Bolum, profile.Sinif, profile.Rol, profile.OlusturulmaTarihi,
            Email = User.FindFirstValue(ClaimTypes.Email) });
    }

    [HttpPut]
    [EndpointSummary("Giriş yapan kullanıcının profilini oluşturur veya günceller.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(UpdateProfileRequest request, CancellationToken ct)
    {
        if (!TryUserId(out var id)) return Unauthorized(new { message = "Geçerli kullanıcı oturumu gerekli." });
        var name = request.AdSoyad.Trim();
        if (name.Length < 2) return BadRequest(new { message = "Ad soyad en az 2 karakter olmalıdır." });
        var bolum = request.Bolum?.Trim();
        var sinif = request.Sinif?.Trim();
        // Atomic upsert also handles simultaneous first requests. Existing roles are never overwritten.
        // Missing or null optional fields preserve existing values; an empty string clears the text.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Profiller" ("Id", "AdSoyad", "Bolum", "Sinif", "Rol", "OlusturulmaTarihi")
            VALUES ({id}, {name}, {bolum}, {sinif}, 'Ogrenci', {DateTimeOffset.UtcNow})
            ON CONFLICT ("Id") DO UPDATE SET
                "AdSoyad" = EXCLUDED."AdSoyad",
                "Bolum" = COALESCE(EXCLUDED."Bolum", "Profiller"."Bolum"),
                "Sinif" = COALESCE(EXCLUDED."Sinif", "Profiller"."Sinif")
            """, ct);
        return await Get(ct);
    }

    private bool TryUserId(out Guid id) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id) && id != Guid.Empty;
}
