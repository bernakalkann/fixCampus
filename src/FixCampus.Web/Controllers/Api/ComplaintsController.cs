using System.Security.Claims;
using FixCampus.Web.Authorization;
using FixCampus.Web.Contracts;
using FixCampus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixCampus.Web.Controllers.Api;

[ApiController, Route("api/sikayetler"), Authorize(Policy = AppPolicies.StudentAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ComplaintsController(ListingReportService reports) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Görünür bir ilanı inceleme için bildirir.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create(CreateComplaintRequest request, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
            return Challenge("Supabase");

        if (request.IlanId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(request.IlanId), "İlan kimliği zorunludur.");
            return ValidationProblem(ModelState);
        }

        return await reports.SubmitAsync(request.IlanId, userId, request.Neden, ct) switch
        {
            ReportSubmission.Saved => NoContent(),
            ReportSubmission.NotFound => NotFound(new { message = "İlan bulunamadı." }),
            ReportSubmission.Forbidden => Forbid("Supabase"),
            ReportSubmission.Duplicate => Conflict(new { message = "Bu ilanı daha önce bildirdiniz." }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Bildirim hizmetine şu anda ulaşılamıyor. Lütfen tekrar deneyin." })
        };
    }
}
