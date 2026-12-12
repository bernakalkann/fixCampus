using System.Data.Common;
using System.Security.Claims;
using FixCampus.Web.Models;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixCampus.Web.Controllers;

[Authorize]
[Route("Ilanlar/Bildir/{id:guid}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IlanBildirimleriController(
    ListingReportService reports,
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
            var listing = await reports.FindTargetAsync(id, userId, ct);
            if (listing is null) return NotFound();
            if (listing.OwnerId == userId) return Forbid();

            model = new ListingReportViewModel(id, listing.Title, listing.AlreadyReported) { Bildirim = input ?? new() };
            if (input is null) return View(nameof(Bildir), model);
            if (listing.AlreadyReported) return AlreadyReported(model);

            if (!ModelState.IsValid)
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                return View(nameof(Bildir), model);
            }

            return await reports.SubmitAsync(id, userId, input.Neden, ct) switch
            {
                ReportSubmission.Saved => RedirectToAction(nameof(Bildir), new { id }),
                ReportSubmission.NotFound => NotFound(),
                ReportSubmission.Forbidden => Forbid(),
                ReportSubmission.Duplicate => AlreadyReported(model),
                _ => ServiceUnavailable(model)
            };
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "İlan bildirimi tamamlanamadı: {ListingId}", id);
            return ServiceUnavailable(model ?? new ListingReportViewModel(id, null) { Bildirim = input ?? new() });
        }
    }

    private IActionResult AlreadyReported(ListingReportViewModel model)
    {
        Response.StatusCode = StatusCodes.Status409Conflict;
        return View(nameof(Bildir), model with { AlreadyReported = true });
    }

    private IActionResult ServiceUnavailable(ListingReportViewModel model)
    {
        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ModelState.AddModelError(string.Empty, "Bildirim hizmetine şu anda ulaşılamıyor. Lütfen tekrar deneyin.");
        return View(nameof(Bildir), model);
    }
}
