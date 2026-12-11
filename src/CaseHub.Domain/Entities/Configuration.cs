namespace CaseHub.Domain.Entities;

/// <summary>A reusable "action" that must be done: a check, a form, a meeting, a document.</summary>
public class RequirementDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool RequiresDocument { get; set; }
    public bool RequiresNote { get; set; }
    /// <summary>Days a completion stays valid; null = never expires.</summary>
    public int? ValidityDays { get; set; }
    public string? InfoLink { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CaseType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public SubjectKind SubjectKind { get; set; } = SubjectKind.Household;
    public bool IsActive { get; set; } = true;

    public List<CaseStage> Stages { get; set; } = [];
    public List<CaseTypeRequirement> Requirements { get; set; } = [];
    public List<CaseCloseReason> CloseReasons { get; set; } = [];
    public List<ArrangementType> ArrangementTypes { get; set; } = [];
}

public class CaseStage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseTypeId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public int? SlaDays { get; set; }
}

public class CaseTypeRequirement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseTypeId { get; set; }
    public Guid RequirementDefinitionId { get; set; }
    public CaseRequirementPhase Phase { get; set; }
    public Guid? StageId { get; set; }
    public bool IsMandatory { get; set; } = true;

    public RequirementDefinition? RequirementDefinition { get; set; }
}

public class CaseCloseReason
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseTypeId { get; set; }
    public string Name { get; set; } = "";
}

public class VolunteerRole
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public string Name { get; set; } = "";
    public VolunteerRoleScope Scope { get; set; } = VolunteerRoleScope.Person;
    public string? Description { get; set; }

    public List<VolunteerRoleRequirement> Requirements { get; set; } = [];
}

public class VolunteerRoleRequirement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VolunteerRoleId { get; set; }
    public Guid RequirementDefinitionId { get; set; }
    public VolunteerStage Stage { get; set; }

    public RequirementDefinition? RequirementDefinition { get; set; }
}

public class ArrangementType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseTypeId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }

    public List<ArrangementFunction> Functions { get; set; } = [];
    public List<ArrangementTypeRequirement> Requirements { get; set; } = [];
}

/// <summary>A role someone plays in an arrangement, e.g. "Host Family" (1..1).</summary>
public class ArrangementFunction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ArrangementTypeId { get; set; }
    public string Name { get; set; } = "";
    public int MinCount { get; set; } = 1;
    public int? MaxCount { get; set; }
    public Guid? EligibleRoleId { get; set; }

    public VolunteerRole? EligibleRole { get; set; }
}

public class ArrangementTypeRequirement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ArrangementTypeId { get; set; }
    public Guid RequirementDefinitionId { get; set; }
    public ArrangementRequirementPhase Phase { get; set; }
    public int? RecurrenceDays { get; set; }

    public RequirementDefinition? RequirementDefinition { get; set; }
}
