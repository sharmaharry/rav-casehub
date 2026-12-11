using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

public sealed record NoteView(Note Note, string? AuthorName, string? ApproverName, bool CanEdit);

/// <summary>Case notes with a draft → approved workflow. Approved notes are immutable.</summary>
public class NoteService(AppDb appDb, CurrentUser user)
{
    public async Task<List<NoteView>> ListAsync(SubjectType subjectType, Guid subjectId)
    {
        await using var db = await appDb.OpenAsync(Permissions.NotesView);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        var notes = await db.Notes.AsNoTracking().Where(n => n.SubjectType == subjectType && n.SubjectId == subjectId)
            .OrderByDescending(n => n.OccurredAt ?? n.CreatedAt).ToListAsync();
        return await ToViewsAsync(db, notes);
    }

    /// <summary>Notes on a case plus all of its arrangements.</summary>
    public async Task<List<NoteView>> ListForCaseAsync(Guid caseId)
    {
        await using var db = await appDb.OpenAsync(Permissions.NotesView);
        await Subjects.EnsureInLocationAsync(db, user, SubjectType.Case, caseId);
        var arrIds = await db.Arrangements.Where(a => a.CaseId == caseId).Select(a => a.Id).ToListAsync();
        var notes = await db.Notes.AsNoTracking()
            .Where(n => (n.SubjectType == SubjectType.Case && n.SubjectId == caseId)
                        || (n.SubjectType == SubjectType.Arrangement && arrIds.Contains(n.SubjectId)))
            .OrderByDescending(n => n.OccurredAt ?? n.CreatedAt).ToListAsync();
        return await ToViewsAsync(db, notes);
    }

    public async Task<List<NoteView>> DraftsAsync()
    {
        await using var db = await appDb.OpenAsync(Permissions.NotesApprove);
        var notes = await db.Notes.AsNoTracking().Where(n => n.LocationId == user.LocationId && n.Status == NoteStatus.Draft)
            .OrderBy(n => n.CreatedAt).Take(200).ToListAsync();
        return await ToViewsAsync(db, notes);
    }

    public async Task<Guid> AddAsync(SubjectType subjectType, Guid subjectId, string content, DateTime? occurredAt)
    {
        if (string.IsNullOrWhiteSpace(content)) throw new DomainException("The note is empty.");
        if (occurredAt > DateTime.UtcNow.AddMinutes(5)) throw new DomainException("A note cannot be dated in the future.");
        await using var db = await appDb.OpenAsync(Permissions.NotesEdit);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        var note = new Note
        {
            LocationId = user.LocationId, SubjectType = subjectType, SubjectId = subjectId, Content = content.Trim(),
            OccurredAt = occurredAt, CreatedBy = user.UserId
        };
        db.Notes.Add(note);
        await db.SaveChangesAsync();
        return note.Id;
    }

    public async Task UpdateDraftAsync(Guid noteId, string content)
    {
        if (string.IsNullOrWhiteSpace(content)) throw new DomainException("The note is empty.");
        await using var db = await appDb.OpenAsync(Permissions.NotesEdit);
        var n = await LoadEditableAsync(db, noteId);
        n.Content = content.Trim();
        await db.SaveChangesAsync();
    }

    public async Task DeleteDraftAsync(Guid noteId)
    {
        await using var db = await appDb.OpenAsync(Permissions.NotesEdit);
        var n = await LoadEditableAsync(db, noteId);
        db.Notes.Remove(n);
        await db.SaveChangesAsync();
    }

    public async Task ApproveAsync(Guid noteId)
    {
        await using var db = await appDb.OpenAsync(Permissions.NotesApprove);
        var n = await db.Notes.SingleOrDefaultAsync(x => x.Id == noteId) ?? throw new NotFoundException("Note", noteId);
        user.RequireCurrentLocation(n.LocationId);
        if (n.Status == NoteStatus.Approved) return;
        n.Status = NoteStatus.Approved;
        n.ApprovedBy = user.UserId;
        n.ApprovedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task<Note> LoadEditableAsync(CaseHubDbContext db, Guid noteId)
    {
        var n = await db.Notes.SingleOrDefaultAsync(x => x.Id == noteId) ?? throw new NotFoundException("Note", noteId);
        user.RequireCurrentLocation(n.LocationId);
        if (n.Status == NoteStatus.Approved) throw new DomainException("Approved notes cannot be changed. Add a new note instead.");
        if (n.CreatedBy != user.UserId && !user.Has(Permissions.NotesApprove))
            throw new DomainException("Only the author or an approver can change a draft note.");
        return n;
    }

    private async Task<List<NoteView>> ToViewsAsync(CaseHubDbContext db, List<Note> notes)
    {
        var ids = notes.SelectMany(n => new[] { n.CreatedBy, n.ApprovedBy }).Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        string? Name(Guid? id) => id is { } g && names.TryGetValue(g, out var n) ? n : null;
        return notes.Select(n => new NoteView(n, Name(n.CreatedBy), Name(n.ApprovedBy),
            n.Status == NoteStatus.Draft && (n.CreatedBy == user.UserId || user.Has(Permissions.NotesApprove)))).ToList();
    }
}
