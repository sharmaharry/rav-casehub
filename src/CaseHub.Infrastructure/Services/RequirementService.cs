using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>Records completions and exemptions against any subject, and evaluates requirement state.</summary>
public class RequirementService(AppDb appDb, CurrentUser user)
{
    public async Task<CompletedRequirement> CompleteAsync(SubjectType subjectType, Guid subjectId, Guid definitionId,
        DateTime completedAt, Guid? documentId = null, string? noteText = null)
    {
        await using var db = await appDb.OpenAsync(Permissions.RequirementsComplete);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);

        var def = await db.RequirementDefinitions.SingleOrDefaultAsync(d => d.Id == definitionId && d.LocationId == user.LocationId)
                  ?? throw new NotFoundException("Requirement", definitionId);
        if (completedAt > DateTime.UtcNow.AddMinutes(5)) throw new DomainException("The completion date cannot be in the future.");
        if (def.RequiresDocument && documentId is null) throw new DomainException($"'{def.Name}' needs a supporting document.");
        if (def.RequiresNote && string.IsNullOrWhiteSpace(noteText)) throw new DomainException($"'{def.Name}' needs a note.");

        if (documentId is { } docId)
        {
            var doc = await db.Documents.SingleOrDefaultAsync(d => d.Id == docId && !d.IsDeleted)
                      ?? throw new NotFoundException("Document", docId);
            if (doc.SubjectType != subjectType || doc.SubjectId != subjectId)
                throw new DomainException("The document belongs to a different record.");
        }

        Note? note = null;
        if (!string.IsNullOrWhiteSpace(noteText))
        {
            note = new Note
            {
                LocationId = user.LocationId, SubjectType = subjectType, SubjectId = subjectId,
                Content = $"[{def.Name}] {noteText.Trim()}", OccurredAt = completedAt, CreatedBy = user.UserId
            };
            db.Notes.Add(note);
        }

        var completion = new CompletedRequirement
        {
            LocationId = user.LocationId, RequirementDefinitionId = def.Id, SubjectType = subjectType, SubjectId = subjectId,
            CompletedAt = completedAt, ExpiresAt = RequirementEvaluator.ExpiryFor(completedAt, def.ValidityDays),
            CompletedBy = user.UserId, DocumentId = documentId, NoteId = note?.Id
        };
        db.CompletedRequirements.Add(completion);
        await db.SaveChangesAsync();
        return completion;
    }

    public async Task ExemptAsync(SubjectType subjectType, Guid subjectId, Guid definitionId, string reason, DateTime? until)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Give a reason for the exemption.");
        if (until is { } u && u <= DateTime.UtcNow) throw new DomainException("The exemption end date must be in the future.");
        await using var db = await appDb.OpenAsync(Permissions.RequirementsExempt);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        if (!await db.RequirementDefinitions.AnyAsync(d => d.Id == definitionId && d.LocationId == user.LocationId))
            throw new NotFoundException("Requirement", definitionId);

        db.ExemptedRequirements.Add(new ExemptedRequirement
        {
            LocationId = user.LocationId, RequirementDefinitionId = definitionId, SubjectType = subjectType,
            SubjectId = subjectId, Reason = reason.Trim(), ExemptUntil = until, ExemptedBy = user.UserId
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Undo a completion recorded in error (audited).</summary>
    public async Task RemoveCompletionAsync(Guid completionId)
    {
        await using var db = await appDb.OpenAsync(Permissions.RequirementsExempt);
        var c = await db.CompletedRequirements.SingleOrDefaultAsync(x => x.Id == completionId && x.LocationId == user.LocationId)
                ?? throw new NotFoundException("Completion", completionId);
        db.CompletedRequirements.Remove(c);
        await db.SaveChangesAsync();
    }

    public async Task<List<CompletedRequirement>> HistoryAsync(SubjectType subjectType, Guid subjectId)
    {
        await using var db = await appDb.OpenAsync(Subjects.ViewPermission(subjectType));
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        return await db.CompletedRequirements.Include(c => c.RequirementDefinition)
            .Where(c => c.SubjectType == subjectType && c.SubjectId == subjectId)
            .OrderByDescending(c => c.CompletedAt).ToListAsync();
    }

    // ---- Shared loading helpers ----

    internal static async Task<(ILookup<Guid, Completion> Completions, ILookup<Guid, Exemption> Exemptions)> LoadAsync(
        CaseHubDbContext db, SubjectType subjectType, IReadOnlyCollection<Guid> subjectIds)
    {
        var completions = await db.CompletedRequirements.AsNoTracking()
            .Where(c => c.SubjectType == subjectType && subjectIds.Contains(c.SubjectId))
            .Select(c => new { c.SubjectId, c.RequirementDefinitionId, c.CompletedAt, c.ExpiresAt }).ToListAsync();
        var exemptions = await db.ExemptedRequirements.AsNoTracking()
            .Where(e => e.SubjectType == subjectType && subjectIds.Contains(e.SubjectId))
            .Select(e => new { e.SubjectId, e.RequirementDefinitionId, e.ExemptUntil, e.Reason }).ToListAsync();
        return (
            completions.ToLookup(c => c.SubjectId, c => new Completion(c.RequirementDefinitionId, c.CompletedAt, c.ExpiresAt)),
            exemptions.ToLookup(e => e.SubjectId, e => new Exemption(e.RequirementDefinitionId, e.ExemptUntil, e.Reason)));
    }
}

/// <summary>Validates polymorphic (subject_type, subject_id) links, which the database cannot enforce.</summary>
internal static class Subjects
{
    public static async Task<Guid> LocationOfAsync(CaseHubDbContext db, SubjectType type, Guid id)
    {
        Guid? loc = type switch
        {
            SubjectType.Case => await db.Cases.Where(x => x.Id == id).Select(x => (Guid?)x.LocationId).SingleOrDefaultAsync(),
            SubjectType.Arrangement => await db.Arrangements.Where(x => x.Id == id).Select(x => (Guid?)x.Case!.LocationId).SingleOrDefaultAsync(),
            SubjectType.Person => await db.People.Where(x => x.Id == id).Select(x => (Guid?)x.LocationId).SingleOrDefaultAsync(),
            SubjectType.Household => await db.Households.Where(x => x.Id == id).Select(x => (Guid?)x.LocationId).SingleOrDefaultAsync(),
            _ => null
        };
        return loc ?? throw new NotFoundException(type.ToString(), id);
    }

    public static async Task EnsureInLocationAsync(CaseHubDbContext db, CurrentUser user, SubjectType type, Guid id) =>
        user.RequireCurrentLocation(await LocationOfAsync(db, type, id));

    public static string ViewPermission(SubjectType type) =>
        type is SubjectType.Case or SubjectType.Arrangement ? Permissions.CasesView : Permissions.DirectoryView;
}
