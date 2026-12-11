using CaseHub.Domain;
using CaseHub.Domain.Rules;
using Xunit;

namespace CaseHub.Domain.Tests;

public class VolunteerApprovalTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Form = Guid.NewGuid(), Dbs = Guid.NewGuid(), Training = Guid.NewGuid();

    private static readonly StagedRequirement[] Role =
    [
        new(new RequiredItem(Form, "Application form"), VolunteerStage.Application),
        new(new RequiredItem(Dbs, "DBS"), VolunteerStage.Approval),
        new(new RequiredItem(Training, "Training"), VolunteerStage.Onboarding)
    ];

    private static VolunteerStatus Status(IEnumerable<Completion> done, VolunteerStatus? overrideStatus = null) =>
        VolunteerApprovalCalculator.Calculate(Role, done, [], overrideStatus, Now).Status;

    [Fact] public void Prospective_until_application_done() => Assert.Equal(VolunteerStatus.Prospective, Status([]));

    [Fact] public void Applied_after_application() =>
        Assert.Equal(VolunteerStatus.Applied, Status([new Completion(Form, Now.AddDays(-5), null)]));

    [Fact] public void Approved_after_approval_stage() =>
        Assert.Equal(VolunteerStatus.Approved, Status([new(Form, Now.AddDays(-5), null), new(Dbs, Now.AddDays(-1), Now.AddDays(1000))]));

    [Fact] public void Onboarded_when_everything_done() =>
        Assert.Equal(VolunteerStatus.Onboarded, Status([new(Form, Now.AddDays(-5), null), new(Dbs, Now.AddDays(-1), null), new(Training, Now, null)]));

    [Fact] public void Expired_when_approval_check_lapses() =>
        Assert.Equal(VolunteerStatus.Expired, Status([new(Form, Now.AddDays(-900), null), new(Dbs, Now.AddDays(-900), Now.AddDays(-1))]));

    [Fact] public void Override_wins() =>
        Assert.Equal(VolunteerStatus.Denied, Status([new(Form, Now, null), new(Dbs, Now, null)], VolunteerStatus.Denied));

    [Fact]
    public void Only_approved_or_onboarded_can_serve()
    {
        var approved = VolunteerApprovalCalculator.Calculate(Role, [new(Form, Now, null), new(Dbs, Now, null)], [], null, Now);
        Assert.True(approved.CanServe);
        var applied = VolunteerApprovalCalculator.Calculate(Role, [new(Form, Now, null)], [], null, Now);
        Assert.False(applied.CanServe);
    }
}
