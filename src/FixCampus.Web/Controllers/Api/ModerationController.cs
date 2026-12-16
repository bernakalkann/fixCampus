using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers.Api;

[ApiController, Route("api/yonetim"), Authorize(Policy = AppPolicies.AdministratorAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
public sealed class ModerationController(FixCampusDbContext db) : ControllerBase
{
    [HttpGet("sikayetler")]
    [EndpointSummary("Bekleyen veya incelenen şikâyetleri ilan ve kullanıcı bilgileriyle listeler.")]
    [ProducesResponseType<List<AdminComplaintResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListComplaints([FromQuery] string durum = "Bekliyor", CancellationToken ct = default)
    {
        var normalizedDurum = NormalizeComplaintStatus(durum);
        if (normalizedDurum is null)
            return BadRequest(new { message = "Durum Bekliyor veya Incelendi olmalıdır." });

        var complaints = await db.Sikayetler.AsNoTracking()
            .Where(x => x.Durum == normalizedDurum)
            .OrderBy(x => x.OlusturulmaTarihi)
            .Select(x => new AdminComplaintResponse(x.Id, x.IlanId, x.Ilan.Baslik,
                x.Ilan.Tur, x.Ilan.Durum, x.Ilan.Sahip.AdSoyad, x.Bildiren.AdSoyad,
                x.Neden, x.Durum, x.OlusturulmaTarihi))
            .ToListAsync(ct);
        return Ok(complaints);
    }

    public static string? NormalizeComplaintStatus(string? durum) => durum?.Trim() switch
    {
        var value when string.Equals(value, "Bekliyor", StringComparison.OrdinalIgnoreCase) => "Bekliyor",
        var value when string.Equals(value, "Incelendi", StringComparison.OrdinalIgnoreCase) => "Incelendi",
        _ => null
    };

    [HttpPut("sikayetler/{id:guid}")]
    [EndpointSummary("Şikâyeti incelendi olarak kapatır ve isteğe bağlı olarak ilanı gizler.")]
    [ProducesResponseType<AdminComplaintResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReviewComplaint(Guid id, ReviewComplaintRequest request, CancellationToken ct)
    {
        var complaint = await db.Sikayetler.Include(x => x.Ilan)
            .ThenInclude(x => x.Sahip)
            .Include(x => x.Bildiren)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (complaint is null) return NotFound(new { message = "Şikâyet bulunamadı." });
        if (complaint.Durum != "Bekliyor")
            return Conflict(new { message = "Bu şikâyet daha önce incelenmiş." });

        complaint.Durum = "Incelendi";
        if (request.Gizle) complaint.Ilan.Durum = "Gizli";

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "İlan veya şikâyet başka bir işlemde değişti. Listeyi yenileyip tekrar deneyin." });
        }

        return Ok(new AdminComplaintResponse(complaint.Id, complaint.IlanId,
            complaint.Ilan.Baslik, complaint.Ilan.Tur, complaint.Ilan.Durum,
            complaint.Ilan.Sahip.AdSoyad, complaint.Bildiren.AdSoyad, complaint.Neden,
            complaint.Durum, complaint.OlusturulmaTarihi));
    }
}
