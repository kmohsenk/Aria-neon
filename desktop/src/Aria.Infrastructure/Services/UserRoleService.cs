using Aria.Application.Abstractions;
using Aria.Contracts.Auth;
using Aria.Contracts.Common;
using Aria.Contracts.System;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Aria.Infrastructure.Services;

public sealed class UserRoleService(
    AriaDbContext db,
    IPasswordHasher passwordHasher,
    IBusinessClock clock,
    IAuditLogger auditLogger,
    IMemoryCache cache) : IUserRoleService
{
    public async Task<IReadOnlyList<UserSummaryDto>> GetUsersAsync(CancellationToken ct = default) =>
        await db.Users.AsNoTracking()
            .Include(u => u.Role)
            .OrderBy(u => u.Id)
            .Select(u => new UserSummaryDto(
                u.Id, u.Username, u.FullName, u.Phone, u.RoleId, u.Role.Code, u.Role.NameFa, u.IsActive, u.LastLoginAt))
            .ToListAsync(ct);

    public async Task<UserSummaryDto> CreateUserAsync(CreateUserRequest request, long actorUserId, CancellationToken ct = default)
    {
        var username = request.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username.ToLower() == username, ct))
            throw new AriaDomainException("USERNAME_EXISTS", "این نام کاربری قبلاً ثبت شده است.", 409);

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId, ct)
            ?? throw new AriaDomainException("ROLE_NOT_FOUND", "نقش انتخاب شده یافت نشد.", 404);

        var user = new User
        {
            Username = username,
            FullName = request.FullName.Trim(),
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : PersianNumberNormalizer.NormalizeIranianPhone(request.Phone),
            PasswordHash = passwordHasher.Hash(request.Password),
            PinHash = string.IsNullOrWhiteSpace(request.Pin) ? null : passwordHasher.Hash(PersianNumberNormalizer.ToLatinDigits(request.Pin).Trim()),
            RoleId = role.Id,
            IsActive = true,
            CreatedAt = clock.UtcNow,
            UpdatedAt = clock.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("USER_CREATED", "User", user.Id.ToString(), after: new { user.Username, user.FullName, role.Code }, userId: actorUserId, ct: ct);

        return new UserSummaryDto(user.Id, user.Username, user.FullName, user.Phone, role.Id, role.Code, role.NameFa, user.IsActive, user.LastLoginAt);
    }

    public async Task<UserSummaryDto> UpdateUserAsync(long userId, UpdateUserRequest request, long actorUserId, CancellationToken ct = default)
    {
        var user = await db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new AriaDomainException("USER_NOT_FOUND", "کاربر یافت نشد.", 404);

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId, ct)
            ?? throw new AriaDomainException("ROLE_NOT_FOUND", "نقش انتخاب شده یافت نشد.", 404);

        var before = new { user.FullName, user.RoleId, user.IsActive };
        user.FullName = request.FullName.Trim();
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : PersianNumberNormalizer.NormalizeIranianPhone(request.Phone);
        user.RoleId = role.Id;
        user.IsActive = request.IsActive;
        if (!string.IsNullOrWhiteSpace(request.NewPassword))
            user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        if (!string.IsNullOrWhiteSpace(request.NewPin))
            user.PinHash = passwordHasher.Hash(PersianNumberNormalizer.ToLatinDigits(request.NewPin).Trim());
        user.UpdatedAt = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("USER_UPDATED", "User", user.Id.ToString(), before, new { user.FullName, user.RoleId, user.IsActive }, userId: actorUserId, ct: ct);

        return new UserSummaryDto(user.Id, user.Username, user.FullName, user.Phone, role.Id, role.Code, role.NameFa, user.IsActive, user.LastLoginAt);
    }

    public async Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct = default) =>
        await db.Roles.AsNoTracking()
            .Include(r => r.Permissions)
            .OrderBy(r => r.Id)
            .Select(r => new RoleDto(
                r.Id, r.Code, r.NameFa, r.IsSystem, r.MaxDiscountPercent,
                r.Permissions.Select(p => p.PermissionKey).OrderBy(x => x).ToList()))
            .ToListAsync(ct);

    public async Task<RoleDto> CreateRoleAsync(UpsertRoleRequest request, long actorUserId, CancellationToken ct = default)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        if (await db.Roles.AnyAsync(r => r.Code == code, ct))
            throw new AriaDomainException("ROLE_EXISTS", "این کد نقش قبلاً وجود دارد.", 409);

        var role = new Role
        {
            Code = code,
            NameFa = request.NameFa.Trim(),
            IsSystem = false,
            MaxDiscountPercent = Math.Clamp(request.MaxDiscountPercent, 0m, 100m),
            Permissions = request.Permissions.Distinct().Select(p => new RolePermission { PermissionKey = p }).ToList()
        };
        db.Roles.Add(role);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("ROLE_CREATED", "Role", role.Id.ToString(), after: new { role.Code, role.NameFa, request.Permissions }, userId: actorUserId, ct: ct);
        return new RoleDto(role.Id, role.Code, role.NameFa, role.IsSystem, role.MaxDiscountPercent, request.Permissions.Distinct().OrderBy(x => x).ToList());
    }

    public async Task<RoleDto> UpdateRoleAsync(long roleId, UpsertRoleRequest request, long actorUserId, CancellationToken ct = default)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId, ct)
            ?? throw new AriaDomainException("ROLE_NOT_FOUND", "نقش یافت نشد.", 404);

        var beforePerms = role.Permissions.Select(p => p.PermissionKey).ToList();
        role.NameFa = request.NameFa.Trim();
        role.MaxDiscountPercent = Math.Clamp(request.MaxDiscountPercent, 0m, 100m);

        db.RolePermissions.RemoveRange(role.Permissions);
        role.Permissions = request.Permissions.Distinct().Select(p => new RolePermission { RoleId = role.Id, PermissionKey = p }).ToList();

        await db.SaveChangesAsync(ct);
        cache.Remove($"aria:role:perms:{role.Id}");

        await auditLogger.LogAsync("ROLE_UPDATED", "Role", role.Id.ToString(), new { beforePerms }, new { request.NameFa, request.Permissions }, userId: actorUserId, ct: ct);
        return new RoleDto(role.Id, role.Code, role.NameFa, role.IsSystem, role.MaxDiscountPercent, request.Permissions.Distinct().OrderBy(x => x).ToList());
    }

    public async Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        string? action,
        string? entityType,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(x => x.Action == action);
        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(x => x.EntityType == entityType);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new AuditLogDto(
                x.Id, x.UserId, x.ApprovedByUserId, x.Action, x.EntityType, x.EntityId,
                x.BeforeJson, x.AfterJson, x.Reason, x.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<AuditLogDto>(items, total, page, pageSize);
    }
}
