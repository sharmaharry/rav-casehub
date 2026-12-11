using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Users, access roles, locations and the audit log.</summary>
public class AdminService(AppDb appDb, CurrentUser user)
{
    // ---- Users ----

    public async Task<List<UserListItem>> UsersAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        var users = await db.Users.AsNoTracking()
            .Include(u => u.LocationRoles).ThenInclude(r => r.AccessRole)
            .Include(u => u.LocationRoles).ThenInclude(r => r.Location)
            .Where(u => u.OrganizationId == user.OrganizationId).OrderBy(u => u.DisplayName).ToListAsync();
        return users.Select(u => new UserListItem(u.Id, u.DisplayName, u.Email, u.IsActive, u.ExternalSubject.StartsWith("pending:"),
            u.LastLoginAt, u.LocationRoles.Select(r => $"{r.AccessRole!.Name} @ {r.Location!.Name}").OrderBy(s => s).ToList())).ToList();
    }

    /// <summary>All users who can work on cases at the current location (for assignment pickers).</summary>
    public async Task<List<User>> CaseworkersAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        return await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.LocationRoles.Any(r => r.LocationId == user.LocationId
                        && r.AccessRole!.Permissions.Any(p => p.Permission == Permissions.CasesEdit)))
            .OrderBy(u => u.DisplayName).ToListAsync();
    }

    /// <summary>
    /// Invite a user. If the identity-provider subject is not known yet, leave it blank: the user is
    /// linked by e-mail address the first time they sign in.
    /// </summary>
    public async Task<Guid> CreateUserAsync(string displayName, string email, string? externalSubject)
    {
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new DomainException("Enter a name and a valid e-mail address.");
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        email = email.Trim();
        if (await db.Users.AnyAsync(u => u.OrganizationId == user.OrganizationId && u.Email == email))
            throw new DomainException("A user with that e-mail already exists.");
        var u = new User
        {
            OrganizationId = user.OrganizationId, DisplayName = displayName.Trim(), Email = email,
            ExternalSubject = string.IsNullOrWhiteSpace(externalSubject) ? $"pending:{email}" : externalSubject.Trim()
        };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    public async Task SetUserActiveAsync(Guid userId, bool active)
    {
        if (userId == user.UserId && !active) throw new DomainException("You cannot deactivate yourself.");
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        var u = await LoadUserAsync(db, userId);
        u.IsActive = active;
        await db.SaveChangesAsync();
    }

    public async Task<List<UserLocationRole>> UserRolesAsync(Guid userId)
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        await LoadUserAsync(db, userId);
        return await db.UserLocationRoles.AsNoTracking().Include(r => r.AccessRole).Include(r => r.Location)
            .Where(r => r.UserId == userId).ToListAsync();
    }

    public async Task GrantAsync(Guid userId, Guid locationId, Guid accessRoleId)
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        await LoadUserAsync(db, userId);
        if (!await db.Locations.AnyAsync(l => l.Id == locationId && l.OrganizationId == user.OrganizationId)) throw new NotFoundException("Location", locationId);
        if (!await db.AccessRoles.AnyAsync(r => r.Id == accessRoleId && r.OrganizationId == user.OrganizationId)) throw new NotFoundException("Role", accessRoleId);
        if (await db.UserLocationRoles.AnyAsync(r => r.UserId == userId && r.LocationId == locationId && r.AccessRoleId == accessRoleId)) return;
        db.UserLocationRoles.Add(new UserLocationRole { UserId = userId, LocationId = locationId, AccessRoleId = accessRoleId });
        await db.SaveChangesAsync();
    }

    public async Task RevokeAsync(Guid userId, Guid locationId, Guid accessRoleId)
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        await LoadUserAsync(db, userId);
        var r = await db.UserLocationRoles.SingleOrDefaultAsync(x => x.UserId == userId && x.LocationId == locationId && x.AccessRoleId == accessRoleId);
        if (r is null) return;
        if (userId == user.UserId && locationId == user.LocationId
            && await db.AccessRolePermissions.AnyAsync(p => p.AccessRoleId == accessRoleId && p.Permission == Permissions.UsersManage))
            throw new DomainException("You cannot remove your own user-management access.");
        db.UserLocationRoles.Remove(r);
        await db.SaveChangesAsync();
    }

    // ---- Access roles ----

    public async Task<List<AccessRole>> RolesAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        return await db.AccessRoles.AsNoTracking().Include(r => r.Permissions)
            .Where(r => r.OrganizationId == user.OrganizationId).OrderBy(r => r.Name).ToListAsync();
    }

    public async Task<Guid> SaveRoleAsync(Guid id, string name, string? description, IEnumerable<string> permissions)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Role name is required.");
        var perms = permissions.Distinct().ToList();
        var unknown = perms.Except(Permissions.All).ToList();
        if (unknown.Count > 0) throw new DomainException("Unknown permissions: " + string.Join(", ", unknown));

        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        var role = id == Guid.Empty ? null : await db.AccessRoles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == id);
        if (role is null) { role = new AccessRole { OrganizationId = user.OrganizationId }; db.AccessRoles.Add(role); }
        else if (role.OrganizationId != user.OrganizationId) throw new NotFoundException("Role", id);

        role.Name = name.Trim();
        role.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        db.AccessRolePermissions.RemoveRange(role.Permissions.Where(p => !perms.Contains(p.Permission)));
        foreach (var p in perms.Where(p => role.Permissions.All(x => x.Permission != p)))
            db.AccessRolePermissions.Add(new AccessRolePermission { AccessRoleId = role.Id, Permission = p });
        await db.SaveChangesAsync();
        return role.Id;
    }

    // ---- Locations ----

    public async Task<List<Location>> LocationsAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        return await db.Locations.AsNoTracking().Where(l => l.OrganizationId == user.OrganizationId).OrderBy(l => l.Name).ToListAsync();
    }

    public async Task<Guid> CreateLocationAsync(string name, string prefix)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Location name is required.");
        if (string.IsNullOrWhiteSpace(prefix) || prefix.Trim().Length > 10) throw new DomainException("Use a case reference prefix of 1-10 characters.");
        await using var db = await appDb.OpenAsync(Permissions.UsersManage);
        var loc = new Location { OrganizationId = user.OrganizationId, Name = name.Trim(), CaseRefPrefix = prefix.Trim().ToUpperInvariant() };
        db.Locations.Add(loc);
        db.CaseReferenceCounters.Add(new CaseReferenceCounter { LocationId = loc.Id, NextValue = 1 });
        await db.SaveChangesAsync();
        return loc.Id;
    }

    // ---- Audit ----

    public async Task<List<(AuditEvent Event, string? UserName)>> AuditAsync(string? entityType = null, string? entityId = null, int take = 200)
    {
        await using var db = await appDb.OpenAsync(Permissions.AuditView);
        var q = db.AuditEvents.AsNoTracking().Where(a => a.LocationId == user.LocationId);
        if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId);
        var events = await q.OrderByDescending(a => a.Id).Take(take).ToListAsync();
        var ids = events.Where(e => e.UserId is not null).Select(e => e.UserId!.Value).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        return events.Select(e => (e, e.UserId is { } id && names.TryGetValue(id, out var n) ? n : null)).ToList();
    }

    private async Task<User> LoadUserAsync(CaseHubDbContext db, Guid userId)
    {
        var u = await db.Users.SingleOrDefaultAsync(x => x.Id == userId) ?? throw new NotFoundException("User", userId);
        if (u.OrganizationId != user.OrganizationId) throw new NotFoundException("User", userId);
        return u;
    }
}
