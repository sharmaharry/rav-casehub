using CaseHub.Domain.Entities;

namespace CaseHub.Domain.Rules;

/// <summary>
/// Lifecycle rules for cases and arrangements. Each method throws a
/// <see cref="DomainException"/> with a user-facing message when a rule is broken.
/// </summary>
public static class CaseRules
{
    public static CaseStage NextStage(CaseType type, Guid currentStageId)
    {
        var ordered = type.Stages.OrderBy(s => s.SortOrder).ToList();
        var index = ordered.FindIndex(s => s.Id == currentStageId);
        if (index < 0) throw new DomainException("The case's current stage is not part of its case type.");
        if (index == ordered.Count - 1) throw new DomainException("The case is already at its final stage.");
        return ordered[index + 1];
    }

    public static bool IsFirstStage(CaseType type, Guid stageId) =>
        type.Stages.OrderBy(s => s.SortOrder).FirstOrDefault()?.Id == stageId;

    /// <summary>To leave a stage, its stage requirements (and, from the first stage, intake requirements) must be met.</summary>
    public static void EnsureCanAdvance(Case c, IReadOnlyList<RequirementState> stageRequirements,
        IReadOnlyList<RequirementState> intakeRequirements, bool leavingFirstStage)
    {
        EnsureOpen(c);
        var blocking = stageRequirements.Concat(leavingFirstStage ? intakeRequirements : [])
            .Where(s => s.IsMandatory && !s.IsSatisfied).Select(s => s.Name).ToList();
        if (blocking.Count > 0)
            throw new DomainException("Complete these before moving on: " + string.Join(", ", blocking));
    }

    public static void EnsureCanClose(Case c, IReadOnlyList<RequirementState> closeoutRequirements)
    {
        EnsureOpen(c);
        if (c.Arrangements.Any(a => a.IsOpen))
            throw new DomainException("End or cancel all arrangements before closing the case.");
        var blocking = closeoutRequirements.Where(s => s.IsMandatory && !s.IsSatisfied).Select(s => s.Name).ToList();
        if (blocking.Count > 0)
            throw new DomainException("Complete these before closing: " + string.Join(", ", blocking));
    }

    public static void EnsureOpen(Case c)
    {
        if (c.Status != CaseStatus.Open) throw new DomainException("This case is closed.");
    }

    // ---- Arrangements -------------------------------------------------

    public static void EnsureCanStart(Arrangement a, ArrangementType type, IReadOnlyList<RequirementState> setupRequirements,
        DateTime startAt, DateTime nowUtc)
    {
        if (a.Status != ArrangementStatus.Setup)
            throw new DomainException("Only arrangements in set-up can be started.");
        if (startAt > nowUtc.AddMinutes(5))
            throw new DomainException("The start date cannot be in the future.");
        if (startAt < a.RequestedAt.Date)
            throw new DomainException("The start date cannot be before the arrangement was requested.");

        var missingFunctions = type.Functions
            .Where(f => a.Assignments.Count(x => x.IsCurrent && x.ArrangementFunctionId == f.Id) < f.MinCount)
            .Select(f => f.Name).ToList();
        if (missingFunctions.Count > 0)
            throw new DomainException("Assign people to: " + string.Join(", ", missingFunctions));

        var blocking = setupRequirements.Where(s => s.IsMandatory && !s.IsSatisfied).Select(s => s.Name).ToList();
        if (blocking.Count > 0)
            throw new DomainException("Complete set-up first: " + string.Join(", ", blocking));
    }

    public static void EnsureCanEnd(Arrangement a, IReadOnlyList<RequirementState> closeoutRequirements, DateTime endAt, DateTime nowUtc)
    {
        if (a.Status != ArrangementStatus.Active)
            throw new DomainException("Only active arrangements can be ended.");
        if (a.StartedAt is { } start && endAt < start)
            throw new DomainException("An arrangement cannot end before it started.");
        if (endAt > nowUtc.AddMinutes(5))
            throw new DomainException("The end date cannot be in the future.");
        var blocking = closeoutRequirements.Where(s => s.IsMandatory && !s.IsSatisfied).Select(s => s.Name).ToList();
        if (blocking.Count > 0)
            throw new DomainException("Complete these before ending: " + string.Join(", ", blocking));
    }

    public static void EnsureCanCancel(Arrangement a)
    {
        if (a.Status != ArrangementStatus.Setup)
            throw new DomainException("Only arrangements that have not started can be cancelled. End it instead.");
    }

    /// <summary>Checks the function's capacity and the assignee's volunteer approval.</summary>
    public static void EnsureCanAssign(Arrangement a, ArrangementFunction function, Guid? personId, Guid? householdId,
        bool assigneeApprovedForEligibleRole)
    {
        if (!a.IsOpen) throw new DomainException("You can only assign people to open arrangements.");
        if ((personId is null) == (householdId is null))
            throw new DomainException("Assign either a person or a household.");
        var current = a.Assignments.Where(x => x.IsCurrent && x.ArrangementFunctionId == function.Id).ToList();
        if (function.MaxCount is { } max && current.Count >= max)
            throw new DomainException($"'{function.Name}' already has the maximum of {max}.");
        if (current.Any(x => x.PersonId == personId && x.HouseholdId == householdId))
            throw new DomainException("Already assigned to this function.");
        if (function.EligibleRoleId is not null && !assigneeApprovedForEligibleRole)
            throw new DomainException($"The assignee is not an approved volunteer for '{function.EligibleRole?.Name ?? "the required role"}'.");
    }
}
