using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;

namespace CaseHub.Infrastructure.Services;

public sealed record PersonInput(
    string FirstName, string LastName, string? PreferredName = null, DateOnly? DateOfBirth = null,
    string? Gender = null, string? Phone = null, string? Email = null);

public sealed record HouseholdSummary(Guid Id, string Name, string? PrimaryContact, int MemberCount, int OpenCases);

public sealed record CaseListItem(Guid Id, string Reference, string CaseType, string Stage, string SubjectName,
    string? AssignedTo, CaseStatus Status, DateTime OpenedAt, int DaysInStage, bool IsOverdue);

public sealed record CaseFilter(string? Search = null, Guid? CaseTypeId = null, CaseStatus? Status = CaseStatus.Open,
    bool AssignedToMe = false, bool OverdueOnly = false);

public sealed record StageRequirements(CaseStage Stage, IReadOnlyList<RequirementState> Requirements);

public sealed record ArrangementView(
    Arrangement Arrangement,
    IReadOnlyList<RequirementState> Setup,
    IReadOnlyList<MonitoringState> Monitoring,
    IReadOnlyList<RequirementState> Closeout,
    IReadOnlyList<(ArrangementFunction Function, IReadOnlyList<ArrangementAssignment> Assigned)> Functions);

public sealed record CaseDetail(
    Case Case,
    CaseType Type,
    IReadOnlyList<RequirementState> Intake,
    IReadOnlyList<StageRequirements> Stages,
    IReadOnlyList<RequirementState> Closeout,
    IReadOnlyList<ArrangementView> Arrangements,
    bool CanAdvance,
    bool CanClose)
{
    public bool IsFinalStage => Type.Stages.MaxBy(s => s.SortOrder)?.Id == Case.CurrentStageId;
}

public sealed record VolunteerListItem(Guid ApplicationId, string RoleName, SubjectType SubjectType, Guid SubjectId,
    string SubjectName, VolunteerStatus Status, DateTime AppliedAt, int Outstanding);

public sealed record VolunteerDetail(VolunteerRoleApplication Application, VolunteerApproval Approval);

public sealed record CustomFieldEntry(CustomFieldDefinition Definition, CustomFieldValue? Value);

public sealed record DashboardSummary(int OpenCases, int MyCases, int OverdueCases, int ActiveArrangements,
    int ExpiringSoon, int DraftNotes, IReadOnlyList<OpenCaseRow> Overdue, IReadOnlyList<ExpiringRequirementRow> Expiring);

public sealed record UserListItem(Guid Id, string DisplayName, string Email, bool IsActive, bool IsPending,
    DateTime? LastLoginAt, IReadOnlyList<string> Roles);
