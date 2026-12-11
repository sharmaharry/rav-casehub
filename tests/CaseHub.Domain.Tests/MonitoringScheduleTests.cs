using CaseHub.Domain.Rules;
using Xunit;

namespace CaseHub.Domain.Tests;

public class MonitoringScheduleTests
{
    private static readonly DateTime Start = new(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Def = Guid.NewGuid();

    [Fact]
    public void Not_due_before_start()
    {
        var m = MonitoringSchedule.Evaluate(Def, "Check-in", 7, null, null, [], Start);
        Assert.Null(m.NextDueAt);
        Assert.False(m.IsOverdue);
    }

    [Fact]
    public void First_check_due_one_period_after_start()
    {
        var m = MonitoringSchedule.Evaluate(Def, "Check-in", 7, Start, null, [], Start.AddDays(3));
        Assert.Equal(Start.AddDays(7), m.NextDueAt);
        Assert.False(m.IsOverdue);
    }

    [Fact]
    public void Overdue_when_period_passes_without_check()
    {
        var m = MonitoringSchedule.Evaluate(Def, "Check-in", 7, Start, null, [Start.AddDays(6)], Start.AddDays(14));
        Assert.Equal(Start.AddDays(13), m.NextDueAt);
        Assert.True(m.IsOverdue);
    }

    [Fact]
    public void Nothing_due_after_arrangement_ends()
    {
        var m = MonitoringSchedule.Evaluate(Def, "Check-in", 7, Start, Start.AddDays(5), [], Start.AddDays(30));
        Assert.Null(m.NextDueAt);
        Assert.False(m.IsOverdue);
    }
}
