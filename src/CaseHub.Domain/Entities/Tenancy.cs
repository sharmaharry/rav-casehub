namespace CaseHub.Domain.Entities;

public class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Location> Locations { get; set; } = [];
}

public class Location
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = "";
    public string TimeZone { get; set; } = "Europe/London";
    public string CaseRefPrefix { get; set; } = "CASE";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Organization? Organization { get; set; }
}

public class CaseReferenceCounter
{
    public Guid LocationId { get; set; }
    public int NextValue { get; set; } = 1;
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string ExternalSubject { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public Guid? PersonId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }

    public List<UserLocationRole> LocationRoles { get; set; } = [];
}

public class AccessRole
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }

    public List<AccessRolePermission> Permissions { get; set; } = [];
}

public class AccessRolePermission
{
    public Guid AccessRoleId { get; set; }
    public string Permission { get; set; } = "";
}

public class UserLocationRole
{
    public Guid UserId { get; set; }
    public Guid LocationId { get; set; }
    public Guid AccessRoleId { get; set; }

    public User? User { get; set; }
    public Location? Location { get; set; }
    public AccessRole? AccessRole { get; set; }
}
