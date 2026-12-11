using System.Security.Claims;
using CaseHub.Domain;
using CaseHub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CaseHub.Infrastructure.Security;

public sealed record LocationOption(Guid Id, string Name);

public class CaseHubIdentityOptions
{
    /// <summary>Claim holding the stable user id from the identity provider ("sub" for most OIDC providers, "oid" for Entra ID).</summary>
    public string SubjectClaimType { get; set; } = "sub";
    public string EmailClaimType { get; set; } = "email";
    public string NameClaimType { get; set; } = "name";
}

/// <summary>Supplies the signed-in principal (Blazor circuit or HTTP request).</summary>
public interface IPrincipalAccessor
{
    Task<ClaimsPrincipal> GetPrincipalAsync();
}

/// <summary>
/// The signed-in CaseHub user, their locations and per-location permissions.
/// Scoped: one per Blazor circuit / HTTP request.
/// </summary>
public class CurrentUser(IDbContextFactory<CaseHubDbContext> factory, IPrincipalAccessor principalAccessor,
    IOptions<CaseHubIdentityOptions> identityOptions)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<Guid, HashSet<string>> _permissionsByLocation = [];
    private bool _initialized;

    public bool IsRegistered { get; private set; }
    public Guid UserId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string DisplayName { get; private set; } = "";
    public string? UnregisteredSubject { get; private set; }
    public IReadOnlyList<LocationOption> Locations { get; private set; } = [];
    public Guid LocationId { get; private set; }
    public string LocationName => Locations.FirstOrDefault(l => l.Id == LocationId)?.Name ?? "";

    public event Action? LocationChanged;

    public async Task EnsureInitializedAsync()
    {
        if (_initialized) return;
        await _gate.WaitAsync();
        try
        {
            if (_initialized) return;
            await LoadAsync(await principalAccessor.GetPrincipalAsync());
            _initialized = true;
        }
        finally { _gate.Release(); }
    }

    private async Task LoadAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true) return;
        var opts = identityOptions.Value;
        var subject = principal.FindFirst(opts.SubjectClaimType)?.Value
                      ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var email = principal.FindFirst(opts.EmailClaimType)?.Value ?? principal.FindFirst(ClaimTypes.Email)?.Value;
        if (subject is null) return;

        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.ExternalSubject == subject && u.IsActive);

        // First sign-in: an admin may have pre-registered the user by e-mail with a placeholder subject.
        if (user is null && email is not null)
        {
            user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive && u.ExternalSubject.StartsWith("pending:"));
            if (user is not null) user.ExternalSubject = subject;
        }
        if (user is null) { UnregisteredSubject = subject; return; }

        user.LastLoginAt = DateTime.UtcNow;
        db.AuditUserId = user.Id;
        await db.SaveChangesAsync();

        var grants = await db.UserLocationRoles
            .Where(r => r.UserId == user.Id && r.Location!.IsActive)
            .Select(r => new { r.LocationId, LocationName = r.Location!.Name, Perms = r.AccessRole!.Permissions.Select(p => p.Permission) })
            .ToListAsync();

        _permissionsByLocation = grants.GroupBy(g => g.LocationId)
            .ToDictionary(g => g.Key, g => g.SelectMany(x => x.Perms).ToHashSet());
        Locations = grants.Select(g => new LocationOption(g.LocationId, g.LocationName)).DistinctBy(l => l.Id)
            .OrderBy(l => l.Name).ToList();

        UserId = user.Id;
        OrganizationId = user.OrganizationId;
        DisplayName = user.DisplayName;
        IsRegistered = true;
        LocationId = Locations.FirstOrDefault()?.Id ?? Guid.Empty;
    }

    public void SwitchLocation(Guid locationId)
    {
        if (!_permissionsByLocation.ContainsKey(locationId))
            throw new AccessDeniedException("location access");
        LocationId = locationId;
        LocationChanged?.Invoke();
    }

    public bool Has(string permission) => HasAt(permission, LocationId);

    public bool HasAt(string permission, Guid locationId) =>
        _permissionsByLocation.TryGetValue(locationId, out var set) && set.Contains(permission);

    public void Require(string permission) => RequireAt(permission, LocationId);

    public void RequireAt(string permission, Guid locationId)
    {
        if (!IsRegistered || !HasAt(permission, locationId)) throw new AccessDeniedException(permission);
    }

    /// <summary>Tenant isolation: the record must belong to the location the user is working in.</summary>
    public void RequireCurrentLocation(Guid recordLocationId)
    {
        if (recordLocationId != LocationId) throw new NotFoundException("Record", recordLocationId);
    }
}
