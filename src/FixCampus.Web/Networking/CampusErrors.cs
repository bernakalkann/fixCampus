using System.Data.Common;
using FixCampus.Models;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace FixCampus.Web.Networking;

public static class CampusErrors
{
    public static void UseCampusErrors(this WebApplication app)
    {
        // Render in place. Re-executing the original POST risks a second write.
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = error => error switch
            {
                BadHttpRequestException request => request.StatusCode,
                DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
                DbException or DbUpdateException or TimeoutException or HttpRequestException
                    or OperationCanceledException => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status500InternalServerError
            },
            ExceptionHandler = RenderAsync
        });
        // Leave existing form validation, API errors and redirects intact.
        app.UseStatusCodePages(context => RenderAsync(context.HttpContext));
    }

    public static bool WantsJson(HttpRequest request) =>
        request.Path.StartsWithSegments("/api") ||
        request.Path.StartsWithSegments("/Ilanlar/Kategoriler") ||
        request.Headers.XRequestedWith == "XMLHttpRequest";

    private static Task RenderAsync(HttpContext context)
    {
        var status = context.Response.StatusCode;
        var error = ErrorViewModel.ForStatus(status);
        context.Response.Headers.CacheControl = "no-store";
        if (WantsJson(context.Request))
        {
            return Results.Problem(statusCode: status, title: error.Title,
                extensions: new Dictionary<string, object?> { ["message"] = error.Message }).ExecuteAsync(context);
        }

        var view = new ViewResult
        {
            ViewName = "~/Views/Shared/Error.cshtml",
            StatusCode = status,
            ViewData = new ViewDataDictionary<ErrorViewModel>(
                context.RequestServices.GetRequiredService<IModelMetadataProvider>(), new ModelStateDictionary())
                { Model = error }
        };
        return view.ExecuteResultAsync(new ActionContext(context, context.GetRouteData(), new ActionDescriptor()));
    }
}
