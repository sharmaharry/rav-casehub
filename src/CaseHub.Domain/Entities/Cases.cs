namespace CaseHub.Domain.Entities;

public class Case
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public Guid CaseTypeId { get; set; }
    public string Reference { get; set; } = "";
    public Guid? HouseholdId { get; set; }
    public Guid? PersonId { get; set; }
    public Guid CurrentStageId { get; set; }
    public CaseStatus Status { get; set; } = CaseStatus.Open;
    public string? Summary { get; set; }
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime StageEnteredAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public Guid? CloseReasonId { get; set; }
    public Guid? AssignedUserId { get; set; }
    public Guid? CreatedBy { get; set; }
    /// <summary>Concurrency token (ON UPDATE CURRENT_TIMESTAMP(6)).</summary>
    public DateTime UpdatedAt { get; set; }

    public CaseType? CaseType { get; set; }
    public CaseStage? CurrentStage { get; set; }
    public Household? Household { get; set; }
    public Person? Person { get; set; }
    public User? AssignedUser { get; set; }
    public CaseCloseReason? CloseReason { get; set; }
    public List<Arrangement> Arrangements { get; set; } = [];
    public List<CaseStageHistory> StageHistory { get; set; } = [];

    public string SubjectName => Household?.Name ?? Person?.FullName ?? "";
}

public class CaseStageHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }
    public Guid? FromStageId { get; set; }
    public Guid ToStageId { get; set; }
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
    public Guid? ChangedBy { get; set; }
    public string? Comment { get; set; }

    public CaseStage? FromStage { get; set; }
    public CaseStage? ToStage { get; set; }
}

public class Arrangement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }
    public Guid ArrangementTypeId { get; set; }
    public ArrangementStatus Status { get; set; } = ArrangementStatus.Setup;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? Reason { get; set; }
    public Guid? CreatedBy { get; set; }

    public Case? Case { get; set; }
    public ArrangementType? ArrangementType { get; set; }
    public List<ArrangementAssignment> Assignments { get; set; } = [];

    public bool IsOpen => Status is ArrangementStatus.Setup or ArrangementStatus.Active;
}

public class ArrangementAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ArrangementId { get; set; }
    public Guid ArrangementFunctionId { get; set; }
    public Guid? PersonId { get; set; }
    public Guid? HouseholdId { get; set; }
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UnassignedAt { get; set; }
    public Guid? AssignedBy { get; set; }

    public ArrangementFunction? Function { get; set; }
    public Person? Person { get; set; }
    public Household? Household { get; set; }

    public bool IsCurrent => UnassignedAt is null;
    public string AssigneeName => Person?.FullName ?? Household?.Name ?? "";
}

public class VolunteerRoleApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VolunteerRoleId { get; set; }
    public Guid? PersonId { get; set; }
    public Guid? HouseholdId { get; set; }
    public DateTime AppliedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Only Inactive or Denied; otherwise status is computed from requirements.</summary>
    public VolunteerStatus? StatusOverride { get; set; }
    public string? OverrideReason { get; set; }
    public Guid? OverrideBy { get; set; }
    public DateTime? OverrideAt { get; set; }

    public VolunteerRole? VolunteerRole { get; set; }
    public Person? Person { get; set; }
    public Household? Household { get; set; }

    public SubjectType SubjectType => PersonId is not null ? SubjectType.Person : SubjectType.Household;
    public Guid SubjectId => PersonId ?? HouseholdId!.Value;
    public string SubjectName => Person?.FullName ?? Household?.Name ?? "";
}
