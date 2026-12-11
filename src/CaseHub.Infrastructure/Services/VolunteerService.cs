using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Volunteer role applications and their computed approval status.</summary>
public class VolunteerService(AppDb appDb, CurrentUser user)
{
    public async Task<List<VolunteerListItem>> ListAsync(Guid? roleId = null, VolunteerStatus? status = null)
    {
        await using var db = await appDb.OpenAsync(Permissions.VolunteersView);
        var apps = await db.VolunteerRoleApplications.AsNoTracking()
            .Include(a => a.VolunteerRole!).ThenInclude(r => r.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Include(a => a.Person).Include(a => a.Household)
            .Where(a => a.VolunteerRole!.LocationId == user.LocationId && (roleId == null || a.VolunteerRoleId == roleId))
            .ToListAsync();

        var approvals = await CalculateAsync(db, apps, DateTime.UtcNow);
        return apps.Select(a =>
            {
                var ap = approvals[a.Id];
                return new VolunteerListItem(a.Id, a.VolunteerRole!.Name, a.SubjectType, a.SubjectId, a.SubjectName, ap.Status,
                    a.AppliedAt, ap.Requirements.Count(r => !r.State.IsSatisfied));
            })
            .Where(i => status is null || i.Status == status)
            .OrderBy(i => i.SubjectName).ToList();
    }

    public async Task<List<VolunteerDetail>> ForSubjectAsync(SubjectType subjectType, Guid subjectId)
    {
        await using var db = await appDb.OpenAsync(Permissions.VolunteersView);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        var apps = await db.VolunteerRoleApplications.AsNoTracking()
            .Include(a => a.VolunteerRole!).ThenInclude(r => r.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Where(a => subjectType == SubjectType.Person ? a.PersonId == subjectId : a.HouseholdId == subjectId)
            .ToListAsync();
        var approvals = await CalculateAsync(db, apps, DateTime.UtcNow);
        return apps.Select(a => new VolunteerDetail(a, approvals[a.Id])).OrderBy(d => d.Application.VolunteerRole!.Name).ToList();
    }

    public async Task<Guid> ApplyAsync(Guid roleId, Guid? personId, Guid? householdId)
    {
        await using var db = await appDb.OpenAsync(Permissions.VolunteersEdit);
        var role = await db.VolunteerRoles.SingleOrDefaultAsync(r => r.Id == roleId && r.LocationId == user.LocationId)
                   ?? throw new NotFoundException("Volunteer role", roleId);
        if (role.Scope == VolunteerRoleScope.Person && (personId is null || householdId is not null))
            throw new DomainException($"'{role.Name}' is a role for individual people.");
        if (role.Scope == VolunteerRoleScope.Household && (householdId is null || personId is not null))
            throw new DomainException($"'{role.Name}' is a role for households.");

        var subjectType = personId is not null ? SubjectType.Person : SubjectType.Household;
        var subjectId = personId ?? householdId!.Value;
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        if (await db.VolunteerRoleApplications.AnyAsync(a => a.VolunteerRoleId == roleId && a.PersonId == personId && a.HouseholdId == householdId))
            throw new DomainException("There is already an application for this role.");

        var app = new VolunteerRoleApplication { VolunteerRoleId = roleId, PersonId = personId, HouseholdId = householdId };
        db.VolunteerRoleApplications.Add(app);
        await db.SaveChangesAsync();
        return app.Id;
    }

    /// <summary>Mark Inactive or Denied (null clears the override).</summary>
    public async Task SetOverrideAsync(Guid applicationId, VolunteerStatus? status, string? reason)
    {
        if (status is not (null or VolunteerStatus.Inactive or VolunteerStatus.Denied))
            throw new DomainException("Only Inactive or Denied can be set by hand; other statuses come from requirements.");
        if (status is not null && string.IsNullOrWhiteSpace(reason)) throw new DomainException("Give a reason.");
        await using var db = await appDb.OpenAsync(Permissions.VolunteersEdit);
        var app = await db.VolunteerRoleApplications.Include(a => a.VolunteerRole)
                      .SingleOrDefaultAsync(a => a.Id == applicationId) ?? throw new NotFoundException("Application", applicationId);
        user.RequireCurrentLocation(app.VolunteerRole!.LocationId);
        app.StatusOverride = status;
        app.OverrideReason = status is null ? null : reason!.Trim();
        app.OverrideBy = status is null ? null : user.UserId;
        app.OverrideAt = status is null ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------

    internal static async Task<Dictionary<Guid, VolunteerApproval>> CalculateAsync(CaseHubDbContext db,
        IReadOnlyList<VolunteerRoleApplication> apps, DateTime now)
    {
        var result = new Dictionary<Guid, VolunteerApproval>();
        foreach (var group in apps.GroupBy(a => a.SubjectType))
        {
            var ids = group.Select(a => a.SubjectId).Distinct().ToList();
            var (done, ex) = await RequirementService.LoadAsync(db, group.Key, ids);
            foreach (var a in group)
            {
                var staged = a.VolunteerRole!.Requirements.Select(r =>
                    new StagedRequirement(new RequiredItem(r.RequirementDefinitionId, r.RequirementDefinition!.Name), r.Stage));
                result[a.Id] = VolunteerApprovalCalculator.Calculate(staged, done[a.SubjectId], ex[a.SubjectId], a.StatusOverride, now);
            }
        }
        return result;
    }

    /// <summary>
    /// Can this person/household serve in a role? A person also qualifies for a household-scoped
    /// role through any approved household they belong to.
    /// </summary>
    internal static async Task<bool> IsApprovedAsync(CaseHubDbContext db, Guid roleId, Guid? personId, Guid? householdId, DateTime now)
    {
        var householdIds = new List<Guid>();
        if (householdId is { } h) householdIds.Add(h);
        if (personId is { } p)
            householdIds.AddRange(await db.HouseholdMembers.Where(m => m.PersonId == p).Select(m => m.HouseholdId).ToListAsync());

        var apps = await db.VolunteerRoleApplications.AsNoTracking()
            .Include(a => a.VolunteerRole!).ThenInclude(r => r.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Where(a => a.VolunteerRoleId == roleId
                        && ((personId != null && a.PersonId == personId) || (a.HouseholdId != null && householdIds.Contains(a.HouseholdId.Value))))
            .ToListAsync();
        if (apps.Count == 0) return false;
        var approvals = await CalculateAsync(db, apps, now);
        return approvals.Values.Any(a => a.CanServe);
    }
}
