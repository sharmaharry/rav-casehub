using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Data;

/// <summary>
/// Opens a short-lived DbContext per operation (the recommended pattern for Blazor Server)
/// and stamps it with the current user and location for the audit trail.
/// </summary>
public class AppDb(IDbContextFactory<CaseHubDbContext> factory, CurrentUser user)
{
    /// <summary>Opens a context after checking the user holds <paramref name="permission"/> at the current location.</summary>
    public async Task<CaseHubDbContext> OpenAsync(string? permission = null)
    {
        await user.EnsureInitializedAsync();
        if (permission is not null) user.Require(permission);
        var db = await factory.CreateDbContextAsync();
        db.AuditUserId = user.IsRegistered ? user.UserId : null;
        db.AuditLocationId = user.LocationId == Guid.Empty ? null : user.LocationId;
        return db;
    }
}
