namespace CaseHub.Domain;

/// <summary>A business rule was broken. The message is safe to show to users.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>The current user lacks a permission.</summary>
public class AccessDeniedException(string permission)
    : Exception($"You do not have permission to do this ({permission}).")
{
    public string Permission { get; } = permission;
}

public class NotFoundException(string entity, object id) : Exception($"{entity} '{id}' was not found.");
