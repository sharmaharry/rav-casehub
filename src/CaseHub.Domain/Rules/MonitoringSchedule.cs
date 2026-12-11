namespace CaseHub.Domain.Rules;

public sealed record MonitoringState(Guid DefinitionId, string Name, int RecurrenceDays,
    DateTime? LastCompletedAt, DateTime? NextDueAt, bool IsOverdue);

/// <summary>
/// Recurring monitoring for an active arrangement: the next check is due
/// RecurrenceDays after the latest completion (or after the start date).
/// </summary>
public static class MonitoringSchedule
{
    public static MonitoringState Evaluate(Guid definitionId, string name, int recurrenceDays,
        DateTime? startedAt, DateTime? endedAt, IEnumerable<DateTime> completionDates, DateTime nowUtc)
    {
        if (recurrenceDays <= 0) throw new ArgumentOutOfRangeException(nameof(recurrenceDays));

        var last = completionDates.Where(d => startedAt is null || d >= startedAt)
            .DefaultIfEmpty().Max();
        DateTime? lastCompleted = last == default ? null : last;

        if (startedAt is null)
            return new MonitoringState(definitionId, name, recurrenceDays, lastCompleted, null, false);

        var nextDue = (lastCompleted ?? startedAt.Value).AddDays(recurrenceDays);
        if (endedAt is not null && nextDue > endedAt)
            return new MonitoringState(definitionId, name, recurrenceDays, lastCompleted, null, false);

        var asOf = endedAt ?? nowUtc;
        return new MonitoringState(definitionId, name, recurrenceDays, lastCompleted, nextDue, nextDue < asOf);
    }
}
