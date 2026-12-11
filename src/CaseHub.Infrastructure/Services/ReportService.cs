using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Dashboard figures and simple reports, read from the SQL views.</summary>
public class ReportService(AppDb appDb, CurrentUser user)
{
    public async Task<DashboardSummary> DashboardAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        var loc = user.LocationId;
        var open = await db.OpenCases.AsNoTracking().Where(c => c.LocationId == loc).ToListAsync();
        var my = await db.Cases.CountAsync(c => c.LocationId == loc && c.Status == CaseStatus.Open && c.AssignedUserId == user.UserId);
        var activeArr = await db.Arrangements.CountAsync(a => a.Case!.LocationId == loc && (a.Status == ArrangementStatus.Setup || a.Status == ArrangementStatus.Active));
        var expiring = await db.ExpiringRequirements.AsNoTracking().Where(e => e.LocationId == loc).OrderBy(e => e.ExpiresAt).Take(20).ToListAsync();
        var drafts = await db.Notes.CountAsync(n => n.LocationId == loc && n.Status == NoteStatus.Draft);
        var overdue = open.Where(c => c.IsOverdue).OrderByDescending(c => c.DaysInStage).ToList();

        return new DashboardSummary(open.Count, my, overdue.Count, activeArr, expiring.Count, drafts, overdue.Take(20).ToList(), expiring);
    }

    public async Task<List<OpenCaseRow>> OpenCasesAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.CasesView);
        return await db.OpenCases.AsNoTracking().Where(c => c.LocationId == user.LocationId)
            .OrderBy(c => c.CaseType).ThenBy(c => c.Stage).ThenByDescending(c => c.DaysInStage).ToListAsync();
    }

    /// <summary>Case counts by type and stage (open cases) for a simple pipeline view.</summary>
    public async Task<List<(string CaseType, string Stage, int Count, int Overdue)>> PipelineAsync()
    {
        var rows = await OpenCasesAsync();
        return rows.GroupBy(r => (r.CaseType, r.Stage))
            .Select(g => (g.Key.CaseType, g.Key.Stage, g.Count(), g.Count(x => x.IsOverdue))).ToList();
    }

    /// <summary>CSV export of open cases.</summary>
    public async Task<string> OpenCasesCsvAsync()
    {
        var rows = await OpenCasesAsync();
        static string Esc(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        var lines = rows.Select(r => string.Join(",", Esc(r.Reference), Esc(r.CaseType), Esc(r.Stage), Esc(r.SubjectName),
            Esc(r.AssignedTo), r.OpenedAt.ToString("yyyy-MM-dd"), r.DaysInStage, r.SlaDays?.ToString() ?? "", r.IsOverdue ? "Yes" : "No"));
        return "Reference,Case type,Stage,Subject,Assigned to,Opened,Days in stage,SLA days,Overdue\n" + string.Join("\n", lines);
    }
}
