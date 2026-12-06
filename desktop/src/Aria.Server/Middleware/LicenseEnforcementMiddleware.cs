using Aria.Application.Abstractions;
using Aria.Contracts.Common;

namespace Aria.Server.Middleware;

/// <summary>
/// Strict global license gate: blocks ALL business API calls if the software is unlicensed,
/// copied to another machine (HardwareMismatch), tampered, or expired.
/// </summary>
public sealed class LicenseEnforcementMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        // Only health, licensing activation, auth login, and static local-web shell bypass the license gate
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/system/health", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/licensing", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var guard = context.RequestServices.GetRequiredService<ILicenseGuard>();
        var status = await guard.GetStatusAsync(context.RequestAborted);

        if (!status.AllowsReadOperations)
        {
            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            await context.Response.WriteAsJsonAsync(new ApiErrorEnvelope(
                $"LICENSE_{status.State.ToString().ToUpperInvariant()}",
                status.MessageFa,
                new { state = status.State.ToString() }));
            return;
        }

        if (!status.AllowsWriteOperations && !HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            await context.Response.WriteAsJsonAsync(new ApiErrorEnvelope(
                "LICENSE_READ_ONLY_GRACE",
                "لایسنس در دوره ارفاق فقط‌خواندنی است؛ ثبت یا ویرایش اطلاعات مجاز نیست."));
            return;
        }

        await next(context);
    }
}
