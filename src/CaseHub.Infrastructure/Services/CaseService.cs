using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Case lifecycle: open, move through stages, assign, close, reopen.</summary>
public class CaseService(AppDb appDb, CurrentUser user)
{
    public async Task<List<CaseListItem>> ListAsync(CaseFilter filter, int take = 200)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        var now = DateTime.UtcNow;
        var q = db.Cases.AsNoTracking().Where(c => c.LocationId == user.LocationId);
        if (filter.Status is { } st) q = q.Where(c => c.Status == st);
        if (filter.CaseTypeId is { } t) q = q.Where(c => c.CaseTypeId == t);
        if (filter.AssignedToMe) q = q.Where(c => c.AssignedUserId == user.UserId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            q = q.Where(c => c.Reference.Contains(s)
                             || (c.Household != null && c.Household.Name.Contains(s))
                             || (c.Person != null && (c.Person.FirstName.Contains(s) || c.Person.LastName.Contains(s))));
        }

        var rows = await q.OrderByDescending(c => c.OpenedAt).Take(take)
            .Select(c => new
            {
                c.Id, c.Reference, CaseType = c.CaseType!.Name, Stage = c.CurrentStage!.Name, c.CurrentStage.SlaDays,
                Subject = c.Household != null ? c.Household.Name : c.Person!.FirstName + " " + c.Person.LastName,
                AssignedTo = c.AssignedUser != null ? c.AssignedUser.DisplayName : null,
                c.Status, c.OpenedAt, c.StageEnteredAt
            }).ToListAsync();

        var items = rows.Select(r =>
        {
            var days = (int)(now - r.StageEnteredAt).TotalDays;
            var overdue = r.Status == CaseStatus.Open && r.SlaDays is { } sla && days > sla;
            return new CaseListItem(r.Id, r.Reference, r.CaseType, r.Stage, r.Subject, r.AssignedTo, r.Status, r.OpenedAt, days, overdue);
        });
        if (filter.OverdueOnly) items = items.Where(i => i.IsOverdue);
        return items.ToList();
    }

    public async Task<List<Case>> ForSubjectAsync(SubjectKind kind, Guid subjectId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        return await db.Cases.AsNoTracking().Include(c => c.CaseType).Include(c => c.CurrentStage)
            .Where(c => c.LocationId == user.LocationId && (kind == SubjectKind.Household ? c.HouseholdId == subjectId : c.PersonId == subjectId))
            .OrderByDescending(c => c.OpenedAt).ToListAsync();
    }

    public async Task<CaseDetail> GetDetailAsync(Guid caseId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        var c = await LoadCaseGraphAsync(db, caseId, tracking: false);
        return await BuildDetailAsync(db, c, DateTime.UtcNow);
    }

    public async Task<Guid> OpenAsync(Guid caseTypeId, Guid? householdId, Guid? personId, string? summary, Guid? assignedUserId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesEdit);
        var type = await db.CaseTypes.Include(t => t.Stages)
                       .SingleOrDefaultAsync(t => t.Id == caseTypeId && t.LocationId == user.LocationId && t.IsActive)
                   ?? throw new NotFoundException("Case type", caseTypeId);
        var first = type.Stages.OrderBy(s => s.SortOrder).FirstOrDefault()
                    ?? throw new DomainException($"'{type.Name}' has no stages configured.");

        if (type.SubjectKind == SubjectKind.Household)
        {
            if (householdId is null || personId is not null) throw new DomainException($"'{type.Name}' cases are opened for a household.");
            await Subjects.EnsureInLocationAsync(db, user, SubjectType.Household, householdId.Value);
        }
        else
        {
            if (personId is null || householdId is not null) throw new DomainException($"'{type.Name}' cases are opened for a person.");
            await Subjects.EnsureInLocationAsync(db, user, SubjectType.Person, personId.Value);
        }
        if (assignedUserId is { } a) await EnsureAssignableAsync(db, a);

        await using var tx = await db.Database.BeginTransactionAsync();
        var location = await db.Locations.AsNoTracking().SingleAsync(l => l.Id == user.LocationId);
        var number = await NextReferenceNumberAsync(db, user.LocationId);
        var now = DateTime.UtcNow;
        var c = new Case
        {
            LocationId = user.LocationId, CaseTypeId = type.Id, Reference = $"{location.CaseRefPrefix}-{number:D6}",
            HouseholdId = householdId, PersonId = personId, CurrentStageId = first.Id, Summary = summary?.Trim(),
            OpenedAt = now, StageEnteredAt = now, AssignedUserId = assignedUserId, CreatedBy = user.UserId
        };
        db.Cases.Add(c);
        db.CaseStageHistory.Add(new CaseStageHistory { CaseId = c.Id, ToStageId = first.Id, ChangedAt = now, ChangedBy = user.UserId, Comment = "Case opened" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return c.Id;
    }

    public async Task AdvanceStageAsync(Guid caseId, string? comment)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesEdit);
        var c = await LoadCaseGraphAsync(db, caseId, tracking: true);
        var detail = await BuildDetailAsync(db, c, DateTime.UtcNow);
        var current = detail.Stages.Single(s => s.Stage.Id == c.CurrentStageId);
        CaseRules.EnsureCanAdvance(c, current.Requirements, detail.Intake, CaseRules.IsFirstStage(detail.Type, c.CurrentStageId));
        var next = CaseRules.NextStage(detail.Type, c.CurrentStageId);
        MoveTo(db, c, next.Id, comment);
        await SaveAsync(db);
    }

    /// <summary>Send a case back to an earlier stage (e.g. more assessment needed).</summary>
    public async Task ReturnToStageAsync(Guid caseId, Guid stageId, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) throw new DomainException("Explain why the case is going back.");
        await using var db = await appDb.OpenAsync(Permissions.CasesEdit);
        var c = await LoadCaseGraphAsync(db, caseId, tracking: true);
        CaseRules.EnsureOpen(c);
        var stages = c.CaseType!.Stages;
        var target = stages.SingleOrDefault(s => s.Id == stageId) ?? throw new NotFoundException("Stage", stageId);
        if (target.SortOrder >= c.CurrentStage!.SortOrder) throw new DomainException("You can only return to an earlier stage.");
        MoveTo(db, c, target.Id, comment);
        await SaveAsync(db);
    }

    public async Task AssignAsync(Guid caseId, Guid? userId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesEdit);
        var c = await db.Cases.SingleOrDefaultAsync(x => x.Id == caseId) ?? throw new NotFoundException("Case", caseId);
        user.RequireCurrentLocation(c.LocationId);
        if (userId is { } u) await EnsureAssignableAsync(db, u);
        c.AssignedUserId = userId;
        await SaveAsync(db);
    }

    public async Task UpdateSummaryAsync(Guid caseId, string? summary)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesEdit);
        var c = await db.Cases.SingleOrDefaultAsync(x => x.Id == caseId) ?? throw new NotFoundException("Case", caseId);
        user.RequireCurrentLocation(c.LocationId);
        c.Summary = string.IsNullOrWhiteSpace(summary) ? null : summary.Trim();
        await SaveAsync(db);
    }

    public async Task CloseAsync(Guid caseId, Guid closeReasonId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesClose);
        var c = await LoadCaseGraphAsync(db, caseId, tracking: true);
        if (c.CaseType!.CloseReasons.All(r => r.Id != closeReasonId)) throw new DomainException("Choose a close reason for this case type.");
        var detail = await BuildDetailAsync(db, c, DateTime.UtcNow);
        CaseRules.EnsureCanClose(c, detail.Closeout);
        c.Status = CaseStatus.Closed;
        c.ClosedAt = DateTime.UtcNow;
        c.CloseReasonId = closeReasonId;
        await SaveAsync(db);
    }

    public async Task ReopenAsync(Guid caseId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Give a reason for reopening.");
        await using var db = await appDb.OpenAsync(Permissions.CasesClose);
        var c = await db.Cases.SingleOrDefaultAsync(x => x.Id == caseId) ?? throw new NotFoundException("Case", caseId);
        user.RequireCurrentLocation(c.LocationId);
        if (c.Status != CaseStatus.Closed) throw new DomainException("The case is already open.");
        c.Status = CaseStatus.Open;
        c.ClosedAt = null;
        c.CloseReasonId = null;
        db.CaseStageHistory.Add(new CaseStageHistory
        {
            CaseId = c.Id, FromStageId = c.CurrentStageId, ToStageId = c.CurrentStageId, ChangedBy = user.UserId,
            Comment = "Reopened: " + reason.Trim()
        });
        await SaveAsync(db);
    }

    public async Task<List<CaseStageHistory>> HistoryAsync(Guid caseId)
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        var loc = await Subjects.LocationOfAsync(db, SubjectType.Case, caseId);
        user.RequireCurrentLocation(loc);
        return await db.CaseStageHistory.AsNoTracking().Include(h => h.FromStage).Include(h => h.ToStage)
            .Where(h => h.CaseId == caseId).OrderByDescending(h => h.ChangedAt).ToListAsync();
    }

    // ------------------------------------------------------------------

    internal async Task<Case> LoadCaseGraphAsync(CaseHubDbContext db, Guid caseId, bool tracking)
    {
        IQueryable<Case> q = db.Cases.AsSplitQuery()
            .Include(c => c.CaseType!).ThenInclude(t => t.Stages)
            .Include(c => c.CaseType!).ThenInclude(t => t.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Include(c => c.CaseType!).ThenInclude(t => t.CloseReasons)
            .Include(c => c.CaseType!).ThenInclude(t => t.ArrangementTypes).ThenInclude(a => a.Functions).ThenInclude(f => f.EligibleRole)
            .Include(c => c.CaseType!).ThenInclude(t => t.ArrangementTypes).ThenInclude(a => a.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Include(c => c.CurrentStage)
            .Include(c => c.Household)
            .Include(c => c.Person)
            .Include(c => c.AssignedUser)
            .Include(c => c.CloseReason)
            .Include(c => c.Arrangements).ThenInclude(a => a.ArrangementType)
            .Include(c => c.Arrangements).ThenInclude(a => a.Assignments).ThenInclude(x => x.Person)
            .Include(c => c.Arrangements).ThenInclude(a => a.Assignments).ThenInclude(x => x.Household);
        if (!tracking) q = q.AsNoTracking();
        var c = await q.SingleOrDefaultAsync(x => x.Id == caseId) ?? throw new NotFoundException("Case", caseId);
        user.RequireCurrentLocation(c.LocationId);
        return c;
    }

    internal static async Task<CaseDetail> BuildDetailAsync(CaseHubDbContext db, Case c, DateTime now)
    {
        var type = c.CaseType!;
        var (caseDone, caseEx) = await RequirementService.LoadAsync(db, SubjectType.Case, [c.Id]);
        IReadOnlyList<RequirementState> Eval(IEnumerable<CaseTypeRequirement> reqs) => RequirementEvaluator.Evaluate(
            reqs.Select(r => new RequiredItem(r.RequirementDefinitionId, r.RequirementDefinition!.Name, r.IsMandatory)),
            caseDone[c.Id], caseEx[c.Id], now);

        var intake = Eval(type.Requirements.Where(r => r.Phase == CaseRequirementPhase.Intake));
        var stages = type.Stages.OrderBy(s => s.SortOrder)
            .Select(s => new StageRequirements(s, Eval(type.Requirements.Where(r => r.Phase == CaseRequirementPhase.Stage && r.StageId == s.Id))))
            .ToList();
        var closeout = Eval(type.Requirements.Where(r => r.Phase == CaseRequirementPhase.Closeout));

        var arrIds = c.Arrangements.Select(a => a.Id).ToList();
        var (arrDone, arrEx) = await RequirementService.LoadAsync(db, SubjectType.Arrangement, arrIds);
        var arrangements = c.Arrangements.OrderByDescending(a => a.RequestedAt).Select(a =>
        {
            var at = type.ArrangementTypes.Single(t => t.Id == a.ArrangementTypeId);
            IReadOnlyList<RequirementState> EvalA(ArrangementRequirementPhase phase) => RequirementEvaluator.Evaluate(
                at.Requirements.Where(r => r.Phase == phase).Select(r => new RequiredItem(r.RequirementDefinitionId, r.RequirementDefinition!.Name)),
                arrDone[a.Id], arrEx[a.Id], now);
            var monitoring = at.Requirements.Where(r => r.Phase == ArrangementRequirementPhase.Monitoring && r.RecurrenceDays is not null)
                .Select(r => MonitoringSchedule.Evaluate(r.RequirementDefinitionId, r.RequirementDefinition!.Name, r.RecurrenceDays!.Value,
                    a.StartedAt, a.EndedAt ?? a.CancelledAt,
                    arrDone[a.Id].Where(x => x.DefinitionId == r.RequirementDefinitionId).Select(x => x.CompletedAt), now))
                .ToList();
            var functions = at.Functions.OrderBy(f => f.Name)
                .Select(f => (f, (IReadOnlyList<ArrangementAssignment>)a.Assignments.Where(x => x.IsCurrent && x.ArrangementFunctionId == f.Id).ToList()))
                .ToList();
            return new ArrangementView(a, EvalA(ArrangementRequirementPhase.Setup), monitoring, EvalA(ArrangementRequirementPhase.Closeout), functions);
        }).ToList();

        var current = stages.Single(s => s.Stage.Id == c.CurrentStageId);
        var isFinal = stages[^1].Stage.Id == c.CurrentStageId;
        var canAdvance = c.Status == CaseStatus.Open && !isFinal
                         && RequirementEvaluator.AllMandatorySatisfied(current.Requirements)
                         && (!CaseRules.IsFirstStage(type, c.CurrentStageId) || RequirementEvaluator.AllMandatorySatisfied(intake));
        var canClose = c.Status == CaseStatus.Open && c.Arrangements.All(a => !a.IsOpen)
                       && RequirementEvaluator.AllMandatorySatisfied(closeout);

        return new CaseDetail(c, type, intake, stages, closeout, arrangements, canAdvance, canClose);
    }

    private void MoveTo(CaseHubDbContext db, Case c, Guid toStageId, string? comment)
    {
        var now = DateTime.UtcNow;
        db.CaseStageHistory.Add(new CaseStageHistory
        {
            CaseId = c.Id, FromStageId = c.CurrentStageId, ToStageId = toStageId, ChangedAt = now, ChangedBy = user.UserId,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()
        });
        c.CurrentStageId = toStageId;
        c.StageEnteredAt = now;
    }

    private async Task EnsureAssignableAsync(CaseHubDbContext db, Guid userId)
    {
        var ok = await db.UserLocationRoles.AnyAsync(r => r.UserId == userId && r.LocationId == user.LocationId && r.User!.IsActive
                                                          && r.AccessRole!.Permissions.Any(p => p.Permission == Permissions.CasesEdit));
        if (!ok) throw new DomainException("That user cannot work on cases at this location.");
    }

    private static async Task SaveAsync(CaseHubDbContext db)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("Someone else changed this case at the same time. Refresh and try again.");
        }
    }

    /// <summary>Atomically takes the next number from case_reference_counters (row lock via LAST_INSERT_ID).</summary>
    private static async Task<long> NextReferenceNumberAsync(CaseHubDbContext db, Guid locationId)
    {
        var id = locationId.ToString();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT IGNORE INTO case_reference_counters (location_id, next_value) VALUES ({id}, 1)");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE case_reference_counters SET next_value = LAST_INSERT_ID(next_value + 1) WHERE location_id = {id}");
        var next = await db.Database.SqlQuery<long>($"SELECT LAST_INSERT_ID() AS Value").SingleAsync();
        return next - 1;
    }
}
