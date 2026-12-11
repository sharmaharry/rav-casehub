namespace CaseHub.Domain.Rules;

public sealed record RequiredItem(Guid DefinitionId, string Name, bool IsMandatory = true);

public sealed record Completion(Guid DefinitionId, DateTime CompletedAt, DateTime? ExpiresAt);

public sealed record Exemption(Guid DefinitionId, DateTime? ExemptUntil, string Reason);

public sealed record RequirementState(
    Guid DefinitionId,
    string Name,
    bool IsMandatory,
    RequirementStatus Status,
    DateTime? CompletedAt,
    DateTime? ExpiresAt,
    string? ExemptReason)
{
    public bool IsSatisfied => Status is RequirementStatus.Met or RequirementStatus.ExpiringSoon or RequirementStatus.Exempt;
}

/// <summary>
/// Pure function that works out where each required item stands for one subject.
/// Order of precedence: a still-valid completion, then a still-valid exemption,
/// then an expired completion, otherwise missing.
/// </summary>
public static class RequirementEvaluator
{
    public const int DefaultExpiringWindowDays = 30;

    public static IReadOnlyList<RequirementState> Evaluate(
        IEnumerable<RequiredItem> required,
        IEnumerable<Completion> completions,
        IEnumerable<Exemption> exemptions,
        DateTime nowUtc,
        int expiringWindowDays = DefaultExpiringWindowDays)
    {
        var byDef = completions.GroupBy(c => c.DefinitionId).ToDictionary(g => g.Key, g => g.ToList());
        var exByDef = exemptions.GroupBy(e => e.DefinitionId).ToDictionary(g => g.Key, g => g.ToList());

        return required.Select(item =>
        {
            byDef.TryGetValue(item.DefinitionId, out var done);
            exByDef.TryGetValue(item.DefinitionId, out var ex);

            var valid = done?
                .Where(c => c.CompletedAt <= nowUtc && (c.ExpiresAt is null || c.ExpiresAt > nowUtc))
                .OrderByDescending(c => c.ExpiresAt ?? DateTime.MaxValue)
                .FirstOrDefault();
            if (valid is not null)
            {
                var soon = valid.ExpiresAt is { } exp && exp <= nowUtc.AddDays(expiringWindowDays);
                return new RequirementState(item.DefinitionId, item.Name, item.IsMandatory,
                    soon ? RequirementStatus.ExpiringSoon : RequirementStatus.Met,
                    valid.CompletedAt, valid.ExpiresAt, null);
            }

            var exemption = ex?.FirstOrDefault(e => e.ExemptUntil is null || e.ExemptUntil > nowUtc);
            if (exemption is not null)
                return new RequirementState(item.DefinitionId, item.Name, item.IsMandatory,
                    RequirementStatus.Exempt, null, exemption.ExemptUntil, exemption.Reason);

            var latest = done?.OrderByDescending(c => c.CompletedAt).FirstOrDefault();
            if (latest is not null && latest.ExpiresAt is not null && latest.ExpiresAt <= nowUtc)
                return new RequirementState(item.DefinitionId, item.Name, item.IsMandatory,
                    RequirementStatus.Expired, latest.CompletedAt, latest.ExpiresAt, null);

            return new RequirementState(item.DefinitionId, item.Name, item.IsMandatory,
                RequirementStatus.Missing, null, null, null);
        }).ToList();
    }

    public static bool AllMandatorySatisfied(IEnumerable<RequirementState> states) =>
        states.Where(s => s.IsMandatory).All(s => s.IsSatisfied);

    /// <summary>Expiry for a new completion given the definition's validity period.</summary>
    public static DateTime? ExpiryFor(DateTime completedAt, int? validityDays) =>
        validityDays is { } d ? completedAt.AddDays(d) : null;
}
