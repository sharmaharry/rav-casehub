namespace CaseHub.Domain.Entities;

public class Person
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? PreferredName { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public string? Concerns { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<HouseholdMember> Memberships { get; set; } = [];
    public List<Address> Addresses { get; set; } = [];
    public List<PhoneNumber> PhoneNumbers { get; set; } = [];
    public List<EmailAddress> EmailAddresses { get; set; } = [];
    public List<PersonRelationship> Relationships { get; set; } = [];

    public string FullName => $"{PreferredName ?? FirstName} {LastName}";

    public int? AgeOn(DateOnly date)
    {
        if (DateOfBirth is not { } dob) return null;
        var age = date.Year - dob.Year;
        if (date < dob.AddYears(age)) age--;
        return age;
    }
}

public class Household
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public string Name { get; set; } = "";
    public Guid? PrimaryContactPersonId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Person? PrimaryContact { get; set; }
    public List<HouseholdMember> Members { get; set; } = [];
}

public class HouseholdMember
{
    public Guid HouseholdId { get; set; }
    public Guid PersonId { get; set; }
    public MemberType MemberType { get; set; } = MemberType.Adult;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

    public Household? Household { get; set; }
    public Person? Person { get; set; }
}

public class PersonRelationship
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    public Guid RelatedPersonId { get; set; }
    public string RelationshipType { get; set; } = "";
    public bool HasLegalCustody { get; set; }
    public bool CanConsent { get; set; }

    public Person? RelatedPerson { get; set; }
}

public class Address
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    public string Line1 { get; set; } = "";
    public string? Line2 { get; set; }
    public string? City { get; set; }
    public string? County { get; set; }
    public string? Postcode { get; set; }
    public string? Country { get; set; } = "United Kingdom";
    public bool IsCurrent { get; set; } = true;

    public override string ToString() =>
        string.Join(", ", new[] { Line1, Line2, City, County, Postcode }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public class PhoneNumber
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    public string Number { get; set; } = "";
    public PhoneType PhoneType { get; set; } = PhoneType.Mobile;
    public bool IsPreferred { get; set; }
}

public class EmailAddress
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    public string Address { get; set; } = "";
    public EmailType EmailType { get; set; } = EmailType.Personal;
    public bool IsPreferred { get; set; }
}

public class CustomFieldDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LocationId { get; set; }
    public CustomFieldEntity EntityType { get; set; }
    public string Name { get; set; } = "";
    public CustomFieldType FieldType { get; set; }
    /// <summary>JSON array of allowed values for Choice fields.</summary>
    public string? OptionsJson { get; set; }
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
}

public class CustomFieldValue
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DefinitionId { get; set; }
    public Guid EntityId { get; set; }
    public string? ValueText { get; set; }
    public decimal? ValueNumber { get; set; }
    public DateOnly? ValueDate { get; set; }
    public bool? ValueBool { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public CustomFieldDefinition? Definition { get; set; }

    public string? Display => ValueText
        ?? ValueNumber?.ToString("0.####")
        ?? ValueDate?.ToString("dd MMM yyyy")
        ?? (ValueBool is { } b ? (b ? "Yes" : "No") : null);
}
