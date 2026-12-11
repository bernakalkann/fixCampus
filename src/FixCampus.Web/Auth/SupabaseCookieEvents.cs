using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using FixCampus.Web.Authorization;
using FixCampus.Web.Networking;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace FixCampus.Web.Auth;

public sealed class SupabaseCookieEvents(SupabaseAuthClient auth, IProfileRoleReader roles, IWebHostEnvironment environment, IConfiguration configuration)
    : CookieAuthenticationEvents
{
    private static readonly object FailureStatus = new();

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        // A POST target may be a delete or update action, not a safe return page.
        if (context.HttpContext.Items[FailureStatus] is int status)
            context.Response.StatusCode = status;
        else if (CampusErrors.WantsJson(context.Request) || !HttpMethods.IsGet(context.Request.Method))
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        else
            return base.RedirectToLogin(context);
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (!CampusErrors.WantsJson(context.Request) && HttpMethods.IsGet(context.Request.Method))
            return base.RedirectToAccessDenied(context);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var token = context.Properties.GetTokenValue("access_token");
        if (context.Principal?.Identity is not ClaimsIdentity identity ||
            !Guid.TryParse(context.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            string.IsNullOrWhiteSpace(token))
        {
            context.RejectPrincipal();
            return;
        }

        if (token.StartsWith("dev-", StringComparison.Ordinal))
        {
            if (!SupabaseAuthClient.CanUseOfflineDemo(environment, configuration))
                context.RejectPrincipal();
            return;
        }

        try
        {
            // Both the Supabase session and the current database role must remain valid.
            using var response = await auth.SendAsync(HttpMethod.Get, "user", token: token,
                ct: context.HttpContext.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is not (400 or 401 or 403))
                    context.HttpContext.Items[FailureStatus] = StatusCodes.Status503ServiceUnavailable;
                context.RejectPrincipal();
                return;
            }
            var user = await SupabaseAuthClient.ReadAsync(response, context.HttpContext.RequestAborted);
            if (!user.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(id.GetString(), out var verifiedId) || verifiedId != userId)
            {
                context.RejectPrincipal();
                return;
            }

            var role = await roles.ReadAsync(userId, context.HttpContext.RequestAborted);
            if (role is not (AppRoles.Student or AppRoles.Administrator))
            {
                context.HttpContext.Items[FailureStatus] = StatusCodes.Status403Forbidden;
                context.RejectPrincipal();
                return;
            }

            var oldRoles = identity.FindAll(ClaimTypes.Role).ToArray();
            if (oldRoles.Length != 1 || oldRoles[0].Value != role)
            {
                var updated = new ClaimsIdentity(identity);
                foreach (var claim in updated.FindAll(ClaimTypes.Role).ToArray()) updated.RemoveClaim(claim);
                updated.AddClaim(new Claim(ClaimTypes.Role, role));
                context.ReplacePrincipal(new ClaimsPrincipal(updated));
                context.ShouldRenew = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or DbException or TimeoutException or
            InvalidOperationException or JsonException ||
            (ex is OperationCanceledException && !context.HttpContext.RequestAborted.IsCancellationRequested))
        {
            // A temporary failure must not preserve an old administrator permission.
            context.HttpContext.Items[FailureStatus] = StatusCodes.Status503ServiceUnavailable;
            context.RejectPrincipal();
        }
    }
}
