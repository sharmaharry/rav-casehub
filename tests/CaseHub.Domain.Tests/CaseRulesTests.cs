using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Domain.Rules;
using Xunit;

namespace CaseHub.Domain.Tests;

public class CaseRulesTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static CaseType Type()
    {
        var t = new CaseType { Name = "Support" };
        t.Stages.AddRange([new CaseStage { Name = "Referral", SortOrder = 1 }, new CaseStage { Name = "Support", SortOrder = 2 }]);
        return t;
    }

    private static RequirementState State(string name, RequirementStatus status, bool mandatory = true) =>
        new(Guid.NewGuid(), name, mandatory, status, null, null, null);

    [Fact]
    public void Next_stage_follows_sort_order_and_stops_at_end()
    {
        var t = Type();
        Assert.Equal("Support", CaseRules.NextStage(t, t.Stages[0].Id).Name);
        Assert.Throws<DomainException>(() => CaseRules.NextStage(t, t.Stages[1].Id));
    }

    [Fact]
    public void Cannot_advance_with_missing_stage_or_intake_requirements()
    {
        var c = new Case();
        var ex = Assert.Throws<DomainException>(() =>
            CaseRules.EnsureCanAdvance(c, [State("Assessment", RequirementStatus.Missing)], [], leavingFirstStage: false));
        Assert.Contains("Assessment", ex.Message);
        Assert.Throws<DomainException>(() =>
            CaseRules.EnsureCanAdvance(c, [], [State("Consent", RequirementStatus.Missing)], leavingFirstStage: true));
        CaseRules.EnsureCanAdvance(c, [], [State("Consent", RequirementStatus.Missing)], leavingFirstStage: false);
    }

    [Fact]
    public void Cannot_close_with_open_arrangement()
    {
        var c = new Case();
        c.Arrangements.Add(new Arrangement { Status = ArrangementStatus.Active });
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanClose(c, []));
        c.Arrangements[0].Status = ArrangementStatus.Ended;
        CaseRules.EnsureCanClose(c, []);
    }

    [Fact]
    public void Closed_case_cannot_advance()
    {
        var c = new Case { Status = CaseStatus.Closed };
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanAdvance(c, [], [], false));
    }

    [Fact]
    public void Arrangement_cannot_end_before_it_started()
    {
        var a = new Arrangement { Status = ArrangementStatus.Active, StartedAt = Now.AddDays(-2) };
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanEnd(a, [], Now.AddDays(-3), Now));
        CaseRules.EnsureCanEnd(a, [], Now.AddDays(-1), Now);
    }

    [Fact]
    public void Arrangement_cannot_be_cancelled_after_it_started()
    {
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanCancel(new Arrangement { Status = ArrangementStatus.Active }));
        CaseRules.EnsureCanCancel(new Arrangement { Status = ArrangementStatus.Setup });
    }

    [Fact]
    public void Start_needs_minimum_assignments_and_setup_requirements()
    {
        var type = new ArrangementType();
        var host = new ArrangementFunction { Name = "Host", MinCount = 1, MaxCount = 1 };
        type.Functions.Add(host);
        var a = new Arrangement { RequestedAt = Now.AddDays(-5) };

        var ex = Assert.Throws<DomainException>(() => CaseRules.EnsureCanStart(a, type, [], Now, Now));
        Assert.Contains("Host", ex.Message);

        a.Assignments.Add(new ArrangementAssignment { ArrangementFunctionId = host.Id, PersonId = Guid.NewGuid() });
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanStart(a, type, [State("Plan", RequirementStatus.Missing)], Now, Now));
        CaseRules.EnsureCanStart(a, type, [State("Plan", RequirementStatus.Met)], Now, Now);
    }

    [Fact]
    public void Assignment_respects_capacity_and_approval()
    {
        var fn = new ArrangementFunction { Name = "Host", MaxCount = 1, EligibleRoleId = Guid.NewGuid() };
        var a = new Arrangement();
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanAssign(a, fn, Guid.NewGuid(), null, assigneeApprovedForEligibleRole: false));
        CaseRules.EnsureCanAssign(a, fn, Guid.NewGuid(), null, assigneeApprovedForEligibleRole: true);
        a.Assignments.Add(new ArrangementAssignment { ArrangementFunctionId = fn.Id, PersonId = Guid.NewGuid() });
        Assert.Throws<DomainException>(() => CaseRules.EnsureCanAssign(a, fn, Guid.NewGuid(), null, true));
    }
}
