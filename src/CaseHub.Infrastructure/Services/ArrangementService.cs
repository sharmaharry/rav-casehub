using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Arrangements within a case: set-up, assignments, start, end, cancel.</summary>
public class ArrangementService(AppDb appDb, CurrentUser user, CaseService cases)
{
    public async Task<Guid> CreateAsync(Guid caseId, Guid arrangementTypeId, string? reason)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var c = await cases.LoadCaseGraphAsync(db, caseId, tracking: true);
        CaseRules.EnsureOpen(c);
        if (c.CaseType!.ArrangementTypes.All(t => t.Id != arrangementTypeId))
            throw new DomainException("That arrangement type is not available for this case type.");
        var a = new Arrangement { CaseId = c.Id, ArrangementTypeId = arrangementTypeId, Reason = reason?.Trim(), CreatedBy = user.UserId };
        db.Arrangements.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    public async Task AssignAsync(Guid arrangementId, Guid functionId, Guid? personId, Guid? householdId)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (c, a) = await LoadAsync(db, arrangementId);
        var function = c.CaseType!.ArrangementTypes.Single(t => t.Id == a.ArrangementTypeId).Functions.SingleOrDefault(f => f.Id == functionId)
                       ?? throw new NotFoundException("Function", functionId);
        if (personId is { } p) await Subjects.EnsureInLocationAsync(db, user, SubjectType.Person, p);
        if (householdId is { } h) await Subjects.EnsureInLocationAsync(db, user, SubjectType.Household, h);

        var approved = function.EligibleRoleId is not { } roleId
                       || await VolunteerService.IsApprovedAsync(db, roleId, personId, householdId, DateTime.UtcNow);
        CaseRules.EnsureCanAssign(a, function, personId, householdId, approved);

        db.ArrangementAssignments.Add(new ArrangementAssignment
        {
            ArrangementId = a.Id, ArrangementFunctionId = function.Id, PersonId = personId, HouseholdId = householdId, AssignedBy = user.UserId
        });
        await db.SaveChangesAsync();
    }

    public async Task UnassignAsync(Guid arrangementId, Guid assignmentId)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (_, a) = await LoadAsync(db, arrangementId);
        var x = a.Assignments.SingleOrDefault(s => s.Id == assignmentId && s.IsCurrent) ?? throw new NotFoundException("Assignment", assignmentId);
        x.UnassignedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task StartAsync(Guid arrangementId, DateTime startAt)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (c, a) = await LoadAsync(db, arrangementId);
        var detail = await CaseService.BuildDetailAsync(db, c, DateTime.UtcNow);
        var view = detail.Arrangements.Single(v => v.Arrangement.Id == a.Id);
        CaseRules.EnsureCanStart(a, c.CaseType!.ArrangementTypes.Single(t => t.Id == a.ArrangementTypeId), view.Setup, startAt, DateTime.UtcNow);
        a.Status = ArrangementStatus.Active;
        a.StartedAt = startAt;
        await db.SaveChangesAsync();
    }

    public async Task EndAsync(Guid arrangementId, DateTime endAt)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (c, a) = await LoadAsync(db, arrangementId);
        var detail = await CaseService.BuildDetailAsync(db, c, DateTime.UtcNow);
        var view = detail.Arrangements.Single(v => v.Arrangement.Id == a.Id);
        CaseRules.EnsureCanEnd(a, view.Closeout, endAt, DateTime.UtcNow);
        a.Status = ArrangementStatus.Ended;
        a.EndedAt = endAt;
        foreach (var x in a.Assignments.Where(x => x.IsCurrent)) x.UnassignedAt = endAt < x.AssignedAt ? x.AssignedAt : endAt;
        await db.SaveChangesAsync();
    }

    public async Task CancelAsync(Guid arrangementId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Give a reason for cancelling.");
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (_, a) = await LoadAsync(db, arrangementId);
        CaseRules.EnsureCanCancel(a);
        var now = DateTime.UtcNow;
        a.Status = ArrangementStatus.Cancelled;
        a.CancelledAt = now;
        a.Reason = string.IsNullOrWhiteSpace(a.Reason) ? reason.Trim() : $"{a.Reason} | Cancelled: {reason.Trim()}";
        foreach (var x in a.Assignments.Where(x => x.IsCurrent)) x.UnassignedAt = now;
        await db.SaveChangesAsync();
    }

    /// <summary>Approved volunteers (people and households) who could fill a function.</summary>
    public async Task<List<(Guid? PersonId, Guid? HouseholdId, string Name)>> CandidatesAsync(Guid arrangementId, Guid functionId)
    {
        await using var db = await appDb.OpenAsync(Permissions.ArrangementsEdit);
        var (c, a) = await LoadAsync(db, arrangementId);
        var function = c.CaseType!.ArrangementTypes.Single(t => t.Id == a.ArrangementTypeId).Functions.Single(f => f.Id == functionId);
        if (function.EligibleRoleId is not { } roleId)
        {
            var people = await db.People.AsNoTracking().Where(p => p.LocationId == user.LocationId && p.IsActive)
                .OrderBy(p => p.LastName).Take(200).ToListAsync();
            return people.Select(p => ((Guid?)p.Id, (Guid?)null, p.FullName)).ToList();
        }

        var apps = await db.VolunteerRoleApplications.AsNoTracking()
            .Include(x => x.VolunteerRole!).ThenInclude(r => r.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Include(x => x.Person).Include(x => x.Household)
            .Where(x => x.VolunteerRoleId == roleId).ToListAsync();
        var approvals = await VolunteerService.CalculateAsync(db, apps, DateTime.UtcNow);
        return apps.Where(x => approvals[x.Id].CanServe)
            .Select(x => (x.PersonId, x.HouseholdId, x.SubjectName)).OrderBy(x => x.SubjectName).ToList();
    }

    private async Task<(Case, Arrangement)> LoadAsync(CaseHubDbContext db, Guid arrangementId)
    {
        var caseId = await db.Arrangements.Where(a => a.Id == arrangementId).Select(a => (Guid?)a.CaseId).SingleOrDefaultAsync()
                     ?? throw new NotFoundException("Arrangement", arrangementId);
        var c = await cases.LoadCaseGraphAsync(db, caseId, tracking: true);
        CaseRules.EnsureOpen(c);
        return (c, c.Arrangements.Single(a => a.Id == arrangementId));
    }
}
