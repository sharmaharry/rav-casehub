using System.Security.Cryptography;
using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Files;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CaseHub.Infrastructure.Services;

/// <summary>
/// Document upload/download. Storage keys are built by the server from the record's own ids
/// ({location}/{subjectType}/{subjectId}/{documentId}), so one upload can never overwrite another.
/// </summary>
public class DocumentService(AppDb appDb, CurrentUser user, IFileStore store, IOptions<FileStoreOptions> options)
{
    public async Task<List<Document>> ListAsync(SubjectType subjectType, Guid subjectId)
    {
        await using var db = await appDb.OpenAsync(Permissions.DocumentsView);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);
        return await db.Documents.AsNoTracking()
            .Where(d => d.SubjectType == subjectType && d.SubjectId == subjectId && !d.IsDeleted)
            .OrderByDescending(d => d.UploadedAt).ToListAsync();
    }

    public async Task<Document> UploadAsync(SubjectType subjectType, Guid subjectId, string fileName, string contentType, Stream content)
    {
        var opts = options.Value;
        var safeName = Path.GetFileName(fileName);
        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(safeName)) throw new DomainException("The file has no name.");
        if (!opts.AllowedExtensions.Contains(ext)) throw new DomainException($"Files of type '{ext}' are not allowed.");

        await using var db = await appDb.OpenAsync(Permissions.DocumentsUpload);
        await Subjects.EnsureInLocationAsync(db, user, subjectType, subjectId);

        var doc = new Document
        {
            LocationId = user.LocationId, SubjectType = subjectType, SubjectId = subjectId, FileName = safeName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            UploadedBy = user.UserId
        };
        doc.StorageKey = $"{doc.LocationId}/{subjectType.ToString().ToLowerInvariant()}/{subjectId}/{doc.Id}{ext}";

        // Buffer to a temp file so we can size-check and hash before committing.
        var temp = Path.GetTempFileName();
        try
        {
            await using (var tmp = File.Create(temp))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await content.ReadAsync(buffer)) > 0)
                {
                    total += read;
                    if (total > opts.MaxFileBytes) throw new DomainException($"Files must be smaller than {opts.MaxFileBytes / (1024 * 1024)} MB.");
                    sha.AppendData(buffer, 0, read);
                    await tmp.WriteAsync(buffer.AsMemory(0, read));
                }
                doc.SizeBytes = total;
                doc.Sha256 = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            }

            await using (var tmp = File.OpenRead(temp)) await store.SaveAsync(doc.StorageKey, tmp);
            db.Documents.Add(doc);
            try { await db.SaveChangesAsync(); }
            catch { await store.DeleteAsync(doc.StorageKey); throw; }
            return doc;
        }
        finally { File.Delete(temp); }
    }

    public async Task<(Document Document, Stream Content)> OpenAsync(Guid documentId)
    {
        await using var db = await appDb.OpenAsync();
        var doc = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && !d.IsDeleted)
                  ?? throw new NotFoundException("Document", documentId);
        user.RequireAt(Permissions.DocumentsView, doc.LocationId);
        return (doc, await store.OpenReadAsync(doc.StorageKey));
    }

    /// <summary>Soft delete: the row stays for the audit trail, the file is kept for retention policies.</summary>
    public async Task DeleteAsync(Guid documentId)
    {
        await using var db = await appDb.OpenAsync(Permissions.DocumentsUpload);
        var doc = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId) ?? throw new NotFoundException("Document", documentId);
        user.RequireCurrentLocation(doc.LocationId);
        if (await db.CompletedRequirements.AnyAsync(c => c.DocumentId == documentId))
            throw new DomainException("This document is evidence for a completed requirement and cannot be removed.");
        doc.IsDeleted = true;
        await db.SaveChangesAsync();
    }
}
