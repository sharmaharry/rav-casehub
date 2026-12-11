namespace CaseHub.Domain.Entities;

public class CompletedRequirement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public Guid RequirementDefinitionId { get; set; }
    public SubjectType SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public DateTime CompletedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public Guid? DocumentId { get; set; }
    public Guid? NoteId { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;

    public RequirementDefinition? RequirementDefinition { get; set; }
}

public class ExemptedRequirement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public Guid RequirementDefinitionId { get; set; }
    public SubjectType SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime? ExemptUntil { get; set; }
    public Guid? ExemptedBy { get; set; }
    public DateTime ExemptedAt { get; set; } = DateTime.UtcNow;
}

public class Note
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public SubjectType SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public string Content { get; set; } = "";
    public NoteStatus Status { get; set; } = NoteStatus.Draft;
    public DateTime? OccurredAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
}

public class Document
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public SubjectType SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public Guid? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
}

public class AuditEvent
{
    public long Id { get; set; }
    public Guid? LocationId { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public Guid? UserId { get; set; }
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public AuditAction Action { get; set; }
    public string? Changes { get; set; }
}

// ---- Keyless rows read from reporting views ----

public class OpenCaseRow
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public string Reference { get; set; } = "";
    public string CaseType { get; set; } = "";
    public string Stage { get; set; } = "";
    public string? SubjectName { get; set; }
    public string? AssignedTo { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime StageEnteredAt { get; set; }
    public int DaysInStage { get; set; }
    public int? SlaDays { get; set; }
    public bool IsOverdue { get; set; }
}

public class ExpiringRequirementRow
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public string Requirement { get; set; } = "";
    public SubjectType SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public DateTime CompletedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int DaysUntilExpiry { get; set; }
}
