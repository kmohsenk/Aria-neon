using System.Security.Claims;
using Aria.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;

namespace Aria.Server.Security;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class PermissionAuthorizationHandler(IServiceScopeFactory scopeFactory)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        var roleIdClaim = context.User.FindFirstValue("role_id");
        if (!long.TryParse(roleIdClaim, out var roleId))
            return;

        using var scope = scopeFactory.CreateScope();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var perms = await authService.GetPermissionsForRoleAsync(roleId);
        if (perms.Contains(requirement.Permission))
            context.Succeed(requirement);
    }
}

public sealed class RequireLicenseModuleFilter(string moduleKey) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var guard = context.HttpContext.RequestServices.GetRequiredService<ILicenseGuard>();
        if (!await guard.IsModuleEnabledAsync(moduleKey, context.HttpContext.RequestAborted))
        {
            return Results.Json(
                new Aria.Contracts.Common.ApiErrorEnvelope(
                    "MODULE_DISABLED",
                    $"ماژول «{moduleKey}» در لایسنس فعلی فعال نیست.",
                    new { module = moduleKey }),
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static long GetUserId(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return long.TryParse(raw, out var id) ? id : 0;
    }

    public static long GetRoleId(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("role_id");
        return long.TryParse(raw, out var id) ? id : 0;
    }
}
