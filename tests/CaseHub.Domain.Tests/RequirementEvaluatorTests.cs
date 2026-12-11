using CaseHub.Domain;
using CaseHub.Domain.Rules;
using Xunit;

namespace CaseHub.Domain.Tests;

public class RequirementEvaluatorTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Dbs = Guid.NewGuid();
    private static readonly RequiredItem[] Required = [new(Dbs, "DBS check")];

    [Fact]
    public void Missing_when_nothing_recorded()
    {
        var s = RequirementEvaluator.Evaluate(Required, [], [], Now).Single();
        Assert.Equal(RequirementStatus.Missing, s.Status);
        Assert.False(s.IsSatisfied);
    }

    [Fact]
    public void Met_when_completion_never_expires()
    {
        var s = RequirementEvaluator.Evaluate(Required, [new Completion(Dbs, Now.AddDays(-400), null)], [], Now).Single();
        Assert.Equal(RequirementStatus.Met, s.Status);
    }

    [Fact]
    public void Expiring_soon_within_window()
    {
        var s = RequirementEvaluator.Evaluate(Required, [new Completion(Dbs, Now.AddDays(-350), Now.AddDays(15))], [], Now).Single();
        Assert.Equal(RequirementStatus.ExpiringSoon, s.Status);
        Assert.True(s.IsSatisfied);
    }

    [Fact]
    public void Expired_when_only_completion_has_lapsed()
    {
        var s = RequirementEvaluator.Evaluate(Required, [new Completion(Dbs, Now.AddDays(-400), Now.AddDays(-35))], [], Now).Single();
        Assert.Equal(RequirementStatus.Expired, s.Status);
        Assert.False(s.IsSatisfied);
    }

    [Fact]
    public void Renewal_wins_over_older_expired_completion()
    {
        var s = RequirementEvaluator.Evaluate(Required,
            [new Completion(Dbs, Now.AddDays(-800), Now.AddDays(-100)), new Completion(Dbs, Now.AddDays(-10), Now.AddDays(355))], [], Now).Single();
        Assert.Equal(RequirementStatus.Met, s.Status);
    }

    [Fact]
    public void Exemption_satisfies_until_it_ends()
    {
        var active = RequirementEvaluator.Evaluate(Required, [], [new Exemption(Dbs, Now.AddDays(5), "Waived by manager")], Now).Single();
        Assert.Equal(RequirementStatus.Exempt, active.Status);
        var lapsed = RequirementEvaluator.Evaluate(Required, [], [new Exemption(Dbs, Now.AddDays(-1), "Waived")], Now).Single();
        Assert.Equal(RequirementStatus.Missing, lapsed.Status);
    }

    [Fact]
    public void Future_dated_completion_does_not_count()
    {
        var s = RequirementEvaluator.Evaluate(Required, [new Completion(Dbs, Now.AddDays(2), null)], [], Now).Single();
        Assert.Equal(RequirementStatus.Missing, s.Status);
    }

    [Fact]
    public void Optional_items_do_not_block()
    {
        var states = RequirementEvaluator.Evaluate([new RequiredItem(Dbs, "Optional", IsMandatory: false)], [], [], Now);
        Assert.True(RequirementEvaluator.AllMandatorySatisfied(states));
    }

    [Fact]
    public void Expiry_is_computed_from_validity()
    {
        Assert.Null(RequirementEvaluator.ExpiryFor(Now, null));
        Assert.Equal(Now.AddDays(365), RequirementEvaluator.ExpiryFor(Now, 365));
    }
}
