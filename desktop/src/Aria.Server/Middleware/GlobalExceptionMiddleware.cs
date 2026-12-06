using Aria.Contracts.Common;
using Aria.Domain.Exceptions;

namespace Aria.Server.Middleware;

public sealed class GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (AriaDomainException ex)
        {
            context.Response.StatusCode = ex.HttpStatus;
            await context.Response.WriteAsJsonAsync(new ApiErrorEnvelope(ex.Code, ex.Message, ex.Details));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new ApiErrorEnvelope(
                "INTERNAL_SERVER_ERROR",
                "خطای داخلی سرور رخ داد. لطفاً لاگ سیستم را بررسی کنید."));
        }
    }
}
