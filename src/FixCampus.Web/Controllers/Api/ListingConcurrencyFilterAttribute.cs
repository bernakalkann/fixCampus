using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Controllers.Api;

internal sealed class ListingConcurrencyFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not DbUpdateConcurrencyException) return;

        context.Result = new ConflictObjectResult(new
        {
            message = "İlan değişti. Güncel ilanı açıp tekrar deneyin."
        });
        context.ExceptionHandled = true;
    }
}
