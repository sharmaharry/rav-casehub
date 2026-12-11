namespace CaseHub.Domain.Rules;

public sealed record StagedRequirement(RequiredItem Item, VolunteerStage Stage);

public sealed record VolunteerApproval(VolunteerStatus Status, IReadOnlyList<(VolunteerStage Stage, RequirementState State)> Requirements)
{
    public bool CanServe => Status is VolunteerStatus.Approved or VolunteerStatus.Onboarded;
}

/// <summary>
/// Works out a volunteer's status for one role from the role's staged requirements:
/// Prospective → Applied (application done) → Approved (approval done) → Onboarded (onboarding done).
/// If an approval requirement lapses the status becomes Expired until it is renewed.
/// </summary>
public static class VolunteerApprovalCalculator
{
    public static VolunteerApproval Calculate(
        IEnumerable<StagedRequirement> roleRequirements,
        IEnumerable<Completion> completions,
        IEnumerable<Exemption> exemptions,
        VolunteerStatus? statusOverride,
        DateTime nowUtc)
    {
        var staged = roleRequirements.ToList();
        var states = RequirementEvaluator.Evaluate(staged.Select(s => s.Item), completions, exemptions, nowUtc);
        var withStage = staged.Zip(states, (s, st) => (s.Stage, st)).ToList();

        if (statusOverride is VolunteerStatus.Inactive or VolunteerStatus.Denied)
            return new VolunteerApproval(statusOverride.Value, withStage);

        bool StageDone(VolunteerStage stage) => withStage.Where(x => x.Stage == stage).All(x => x.st.IsSatisfied);
        bool StageExpired(VolunteerStage stage) =>
            withStage.Where(x => x.Stage == stage).Any(x => x.st.Status == RequirementStatus.Expired);

        VolunteerStatus status;
        if (!StageDone(VolunteerStage.Application))
            status = VolunteerStatus.Prospective;
        else if (StageDone(VolunteerStage.Approval))
            status = StageDone(VolunteerStage.Onboarding) ? VolunteerStatus.Onboarded : VolunteerStatus.Approved;
        else
            status = StageExpired(VolunteerStage.Approval) ? VolunteerStatus.Expired : VolunteerStatus.Applied;

        return new VolunteerApproval(status, withStage);
    }
}
