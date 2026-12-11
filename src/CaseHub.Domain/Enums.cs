namespace CaseHub.Domain;

public enum SubjectKind { Household, Person }

/// <summary>What a requirement completion, note or document is attached to.</summary>
public enum SubjectType { Case, Arrangement, Person, Household }

public enum MemberType { Adult, Child }

public enum PhoneType { Mobile, Home, Work, Other }

public enum EmailType { Personal, Work, Other }

public enum CustomFieldEntity { Person, Household, Case }

public enum CustomFieldType { Text, Number, Date, Boolean, Choice }

public enum CaseStatus { Open, Closed }

public enum CaseRequirementPhase { Intake, Stage, Closeout }

public enum ArrangementStatus { Setup, Active, Ended, Cancelled }

public enum ArrangementRequirementPhase { Setup, Monitoring, Closeout }

public enum VolunteerRoleScope { Person, Household }

public enum VolunteerStage { Application, Approval, Onboarding }

public enum VolunteerStatus { Prospective, Applied, Approved, Onboarded, Expired, Inactive, Denied }

public enum NoteStatus { Draft, Approved }

public enum AuditAction { Created, Updated, Deleted }

public enum RequirementStatus { Missing, Met, ExpiringSoon, Expired, Exempt }
