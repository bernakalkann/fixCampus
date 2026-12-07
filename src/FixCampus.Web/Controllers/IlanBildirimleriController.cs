using System.Data.Common;
using System.Security.Claims;
using FixCampus.Web.Data;
using FixCampus.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers;

[Authorize]
[Route("Ilanlar/Bildir/{id:guid}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IlanBildirimleriController(
    FixCampusDbContext db,
    TimeProvider clock,
    ILogger<IlanBildirimleriController> logger) : Controller
{
    [HttpGet]
    public Task<IActionResult> Bildir([FromRoute] Guid id, CancellationToken ct) => ShowOrSubmitAsync(id, null, ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Bildir(
        [FromRoute] Guid id,
        [Bind(Prefix = nameof(ListingReportViewModel.Bildirim))] ListingReportInput input,
        CancellationToken ct) => ShowOrSubmitAsync(id, input, ct);

    private async Task<IActionResult> ShowOrSubmitAsync(Guid id, ListingReportInput? input, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
            return Challenge();

        ListingReportViewModel? model = null;
        try
        {
            var listing = await FindTargetAsync(id, userId, ct);
            if (listing is null) return NotFound();
            if (listing.OwnerId == userId) return Forbid();

            model = new ListingReportViewModel(id, listing.Title, listing.AlreadyReported) { Bildirim = input ?? new() };
            if (input is null) return View(nameof(Bildir), model);
            if (listing.AlreadyReported) return ReportConflict(model);

            if (!ModelState.IsValid)
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                return View(nameof(Bildir), model);
            }

            // The listing and reporter must remain valid until the insert completes.
            // The existing unique index handles simultaneous submissions by the same reporter.
            var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Sikayetler" ("Id", "IlanId", "BildirenId", "Neden", "Durum", "OlusturulmaTarihi")
                SELECT {Guid.NewGuid()}, i."Id", p."Id", {input.Neden.Trim()}, 'Bekliyor', {clock.GetUtcNow()}
                FROM "Ilanlar" AS i
                JOIN "Profiller" AS p ON p."Id" = {userId}
                WHERE i."Id" = {id} AND i."Durum" <> 'Gizli' AND i."SahipId" <> {userId}
                FOR SHARE OF i, p
                ON CONFLICT ("IlanId", "BildirenId") DO NOTHING
                """, ct);

            if (count == 1)
                return RedirectToAction(nameof(Bildir), new { id });

            var current = await FindTargetAsync(id, userId, ct);
            if (current is null) return NotFound();
            if (current.OwnerId == userId || !await db.Profiller.AnyAsync(x => x.Id == userId, ct)) return Forbid();

            return ReportConflict(model with { Baslik = current.Title, AlreadyReported = current.AlreadyReported });
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "İlan bildirimi tamamlanamadı: {ListingId}", id);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ModelState.AddModelError(string.Empty, "Bildirim hizmetine şu anda ulaşılamıyor. Lütfen tekrar deneyin.");
            return View(nameof(Bildir), model ?? new ListingReportViewModel(id, null));
        }
    }

    private Task<ReportTarget?> FindTargetAsync(Guid id, Guid userId, CancellationToken ct) =>
        db.Ilanlar.AsNoTracking()
            .Where(x => x.Id == id && x.Durum != "Gizli")
            .Select(x => new ReportTarget(x.SahipId, x.Baslik, x.Sikayetler.Any(s => s.BildirenId == userId)))
            .SingleOrDefaultAsync(ct);

    private IActionResult ReportConflict(ListingReportViewModel model)
    {
        Response.StatusCode = StatusCodes.Status409Conflict;
        if (!model.AlreadyReported)
            ModelState.AddModelError(string.Empty, "Bildirim kaydı değişti. Lütfen tekrar deneyin.");
        return View(nameof(Bildir), model);
    }

    private sealed record ReportTarget(Guid OwnerId, string Title, bool AlreadyReported);
}
