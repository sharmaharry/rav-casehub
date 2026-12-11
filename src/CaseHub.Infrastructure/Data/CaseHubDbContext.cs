using System.Text.Json;
using CaseHub.Domain;
using CaseHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace CaseHub.Infrastructure.Data;

/// <summary>
/// EF Core model for database/schema.sql. The SQL script is the source of truth;
/// this mapping mirrors it (snake_case names, enums stored as strings).
/// </summary>
public class CaseHubDbContext(DbContextOptions<CaseHubDbContext> options) : DbContext(options)
{
    /// <summary>Set by <see cref="AppDb"/> so every change is attributed in audit_events.</summary>
    public Guid? AuditUserId { get; set; }
    public Guid? AuditLocationId { get; set; }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<CaseReferenceCounter> CaseReferenceCounters => Set<CaseReferenceCounter>();
    public DbSet<User> Users => Set<User>();
    public DbSet<AccessRole> AccessRoles => Set<AccessRole>();
    public DbSet<AccessRolePermission> AccessRolePermissions => Set<AccessRolePermission>();
    public DbSet<UserLocationRole> UserLocationRoles => Set<UserLocationRole>();

    public DbSet<Person> People => Set<Person>();
    public DbSet<Household> Households => Set<Household>();
    public DbSet<HouseholdMember> HouseholdMembers => Set<HouseholdMember>();
    public DbSet<PersonRelationship> PersonRelationships => Set<PersonRelationship>();
    public DbSet<Address> Addresses => Set<Address>();
    public DbSet<PhoneNumber> PhoneNumbers => Set<PhoneNumber>();
    public DbSet<EmailAddress> EmailAddresses => Set<EmailAddress>();
    public DbSet<CustomFieldDefinition> CustomFieldDefinitions => Set<CustomFieldDefinition>();
    public DbSet<CustomFieldValue> CustomFieldValues => Set<CustomFieldValue>();

    public DbSet<RequirementDefinition> RequirementDefinitions => Set<RequirementDefinition>();
    public DbSet<CaseType> CaseTypes => Set<CaseType>();
    public DbSet<CaseStage> CaseStages => Set<CaseStage>();
    public DbSet<CaseTypeRequirement> CaseTypeRequirements => Set<CaseTypeRequirement>();
    public DbSet<CaseCloseReason> CaseCloseReasons => Set<CaseCloseReason>();
    public DbSet<VolunteerRole> VolunteerRoles => Set<VolunteerRole>();
    public DbSet<VolunteerRoleRequirement> VolunteerRoleRequirements => Set<VolunteerRoleRequirement>();
    public DbSet<ArrangementType> ArrangementTypes => Set<ArrangementType>();
    public DbSet<ArrangementFunction> ArrangementFunctions => Set<ArrangementFunction>();
    public DbSet<ArrangementTypeRequirement> ArrangementTypeRequirements => Set<ArrangementTypeRequirement>();

    public DbSet<Case> Cases => Set<Case>();
    public DbSet<CaseStageHistory> CaseStageHistory => Set<CaseStageHistory>();
    public DbSet<Arrangement> Arrangements => Set<Arrangement>();
    public DbSet<ArrangementAssignment> ArrangementAssignments => Set<ArrangementAssignment>();
    public DbSet<VolunteerRoleApplication> VolunteerRoleApplications => Set<VolunteerRoleApplication>();

    public DbSet<CompletedRequirement> CompletedRequirements => Set<CompletedRequirement>();
    public DbSet<ExemptedRequirement> ExemptedRequirements => Set<ExemptedRequirement>();
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<OpenCaseRow> OpenCases => Set<OpenCaseRow>();
    public DbSet<ExpiringRequirementRow> ExpiringRequirements => Set<ExpiringRequirementRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // All enums are VARCHAR columns holding the enum name (matches the CHECK constraints).
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        // ---- Tenancy & access ----
        b.Entity<Organization>().ToTable("organizations");
        b.Entity<Location>().ToTable("locations");
        b.Entity<CaseReferenceCounter>(e => { e.ToTable("case_reference_counters"); e.HasKey(x => x.LocationId); });
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasMany(x => x.LocationRoles).WithOne(x => x.User).HasForeignKey(x => x.UserId);
        });
        b.Entity<AccessRole>(e =>
        {
            e.ToTable("access_roles");
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.AccessRoleId);
        });
        b.Entity<AccessRolePermission>(e =>
        {
            e.ToTable("access_role_permissions");
            e.HasKey(x => new { x.AccessRoleId, x.Permission });
        });
        b.Entity<UserLocationRole>(e =>
        {
            e.ToTable("user_location_roles");
            e.HasKey(x => new { x.UserId, x.LocationId, x.AccessRoleId });
        });

        // ---- Directory ----
        b.Entity<Person>(e =>
        {
            e.ToTable("people");
            e.HasMany(x => x.Relationships).WithOne().HasForeignKey(x => x.PersonId);
            e.HasMany(x => x.Addresses).WithOne().HasForeignKey(x => x.PersonId);
            e.HasMany(x => x.PhoneNumbers).WithOne().HasForeignKey(x => x.PersonId);
            e.HasMany(x => x.EmailAddresses).WithOne().HasForeignKey(x => x.PersonId);
        });
        b.Entity<Household>(e =>
        {
            e.ToTable("households");
            e.HasOne(x => x.PrimaryContact).WithMany().HasForeignKey(x => x.PrimaryContactPersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<HouseholdMember>(e =>
        {
            e.ToTable("household_members");
            e.HasKey(x => new { x.HouseholdId, x.PersonId });
            e.HasOne(x => x.Household).WithMany(h => h.Members).HasForeignKey(x => x.HouseholdId);
            e.HasOne(x => x.Person).WithMany(p => p.Memberships).HasForeignKey(x => x.PersonId);
        });
        b.Entity<PersonRelationship>(e =>
        {
            e.ToTable("person_relationships");
            e.HasOne(x => x.RelatedPerson).WithMany().HasForeignKey(x => x.RelatedPersonId);
        });
        b.Entity<Address>().ToTable("addresses");
        b.Entity<PhoneNumber>().ToTable("phone_numbers");
        b.Entity<EmailAddress>().ToTable("email_addresses");
        b.Entity<CustomFieldDefinition>().ToTable("custom_field_definitions");
        b.Entity<CustomFieldValue>(e =>
        {
            e.ToTable("custom_field_values");
            e.Property(x => x.ValueNumber).HasPrecision(18, 4);
            e.HasOne(x => x.Definition).WithMany().HasForeignKey(x => x.DefinitionId);
        });

        // ---- Configuration ----
        b.Entity<RequirementDefinition>().ToTable("requirement_definitions");
        b.Entity<CaseType>(e =>
        {
            e.ToTable("case_types");
            e.HasMany(x => x.Stages).WithOne().HasForeignKey(x => x.CaseTypeId);
            e.HasMany(x => x.Requirements).WithOne().HasForeignKey(x => x.CaseTypeId);
            e.HasMany(x => x.CloseReasons).WithOne().HasForeignKey(x => x.CaseTypeId);
            e.HasMany(x => x.ArrangementTypes).WithOne().HasForeignKey(x => x.CaseTypeId);
        });
        b.Entity<CaseStage>().ToTable("case_stages");
        b.Entity<CaseTypeRequirement>(e =>
        {
            e.ToTable("case_type_requirements");
            e.HasOne(x => x.RequirementDefinition).WithMany().HasForeignKey(x => x.RequirementDefinitionId);
            e.HasOne<CaseStage>().WithMany().HasForeignKey(x => x.StageId);
        });
        b.Entity<CaseCloseReason>().ToTable("case_close_reasons");
        b.Entity<VolunteerRole>(e =>
        {
            e.ToTable("volunteer_roles");
            e.HasMany(x => x.Requirements).WithOne().HasForeignKey(x => x.VolunteerRoleId);
        });
        b.Entity<VolunteerRoleRequirement>(e =>
        {
            e.ToTable("volunteer_role_requirements");
            e.HasOne(x => x.RequirementDefinition).WithMany().HasForeignKey(x => x.RequirementDefinitionId);
        });
        b.Entity<ArrangementType>(e =>
        {
            e.ToTable("arrangement_types");
            e.HasMany(x => x.Functions).WithOne().HasForeignKey(x => x.ArrangementTypeId);
            e.HasMany(x => x.Requirements).WithOne().HasForeignKey(x => x.ArrangementTypeId);
        });
        b.Entity<ArrangementFunction>(e =>
        {
            e.ToTable("arrangement_functions");
            e.HasOne(x => x.EligibleRole).WithMany().HasForeignKey(x => x.EligibleRoleId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<ArrangementTypeRequirement>(e =>
        {
            e.ToTable("arrangement_type_requirements");
            e.HasOne(x => x.RequirementDefinition).WithMany().HasForeignKey(x => x.RequirementDefinitionId);
        });

        // ---- Cases ----
        b.Entity<Case>(e =>
        {
            e.ToTable("cases");
            e.HasOne(x => x.CaseType).WithMany().HasForeignKey(x => x.CaseTypeId);
            e.HasOne(x => x.CurrentStage).WithMany().HasForeignKey(x => x.CurrentStageId);
            e.HasOne(x => x.Household).WithMany().HasForeignKey(x => x.HouseholdId);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId);
            e.HasOne(x => x.AssignedUser).WithMany().HasForeignKey(x => x.AssignedUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.CloseReason).WithMany().HasForeignKey(x => x.CloseReasonId);
            e.HasMany(x => x.Arrangements).WithOne(a => a.Case).HasForeignKey(a => a.CaseId);
            e.HasMany(x => x.StageHistory).WithOne().HasForeignKey(h => h.CaseId);
            // Optimistic concurrency: the column is maintained by MySQL (ON UPDATE CURRENT_TIMESTAMP(6)).
            e.Property(x => x.UpdatedAt).IsConcurrencyToken().ValueGeneratedOnAddOrUpdate();
        });
        b.Entity<CaseStageHistory>(e =>
        {
            e.ToTable("case_stage_history");
            e.HasOne(x => x.FromStage).WithMany().HasForeignKey(x => x.FromStageId);
            e.HasOne(x => x.ToStage).WithMany().HasForeignKey(x => x.ToStageId);
        });
        b.Entity<Arrangement>(e =>
        {
            e.ToTable("arrangements");
            e.HasOne(x => x.ArrangementType).WithMany().HasForeignKey(x => x.ArrangementTypeId);
            e.HasMany(x => x.Assignments).WithOne().HasForeignKey(x => x.ArrangementId);
        });
        b.Entity<ArrangementAssignment>(e =>
        {
            e.ToTable("arrangement_assignments");
            e.HasOne(x => x.Function).WithMany().HasForeignKey(x => x.ArrangementFunctionId);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId);
            e.HasOne(x => x.Household).WithMany().HasForeignKey(x => x.HouseholdId);
        });
        b.Entity<VolunteerRoleApplication>(e =>
        {
            e.ToTable("volunteer_role_applications");
            e.HasOne(x => x.VolunteerRole).WithMany().HasForeignKey(x => x.VolunteerRoleId);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId);
            e.HasOne(x => x.Household).WithMany().HasForeignKey(x => x.HouseholdId);
        });

        // ---- Records ----
        b.Entity<CompletedRequirement>(e =>
        {
            e.ToTable("completed_requirements");
            e.HasOne(x => x.RequirementDefinition).WithMany().HasForeignKey(x => x.RequirementDefinitionId);
        });
        b.Entity<ExemptedRequirement>().ToTable("exempted_requirements");
        b.Entity<Note>(e => { e.ToTable("notes"); e.Property(x => x.Content).HasColumnType("mediumtext"); });
        b.Entity<Document>().ToTable("documents");
        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_events");
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Changes).HasColumnType("json");
        });

        // ---- Reporting views ----
        b.Entity<OpenCaseRow>().HasNoKey().ToView("vw_open_cases");
        b.Entity<ExpiringRequirementRow>().HasNoKey().ToView("vw_expiring_requirements");
    }

    // ------------------------------------------------------------------
    // Audit trail: every insert/update/delete is written to audit_events
    // in the same transaction as the change itself.
    // ------------------------------------------------------------------
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Modified && entry.Metadata.FindProperty("UpdatedAt") is { } p
                && entry.Entity is not Case)
                entry.Property(p.Name).CurrentValue = now;
        }

        var audits = ChangeTracker.Entries()
            .Where(e => e.Entity is not AuditEvent && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => ToAudit(e, now))
            .Where(a => a is not null)
            .ToList();
        AuditEvents.AddRange(audits!);

        return await base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges() =>
        throw new NotSupportedException("Use SaveChangesAsync so changes are audited.");

    private AuditEvent? ToAudit(EntityEntry e, DateTime now)
    {
        var key = e.Metadata.FindPrimaryKey();
        if (key is null) return null;
        var keyValue = string.Join("|", key.Properties.Select(p => e.Property(p.Name).CurrentValue?.ToString()));

        Dictionary<string, object?> changes;
        AuditAction action;
        switch (e.State)
        {
            case EntityState.Added:
                action = AuditAction.Created;
                changes = e.Properties.ToDictionary(p => p.Metadata.Name, p => Simplify(p.CurrentValue));
                break;
            case EntityState.Deleted:
                action = AuditAction.Deleted;
                changes = e.Properties.ToDictionary(p => p.Metadata.Name, p => Simplify(p.OriginalValue));
                break;
            default:
                action = AuditAction.Updated;
                changes = e.Properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
                    .ToDictionary(p => p.Metadata.Name, p => (object?)new { from = Simplify(p.OriginalValue), to = Simplify(p.CurrentValue) });
                if (changes.Count == 0) return null;
                break;
        }

        return new AuditEvent
        {
            LocationId = AuditLocationId,
            OccurredAt = now,
            UserId = AuditUserId,
            EntityType = e.Metadata.ClrType.Name,
            EntityId = keyValue,
            Action = action,
            Changes = JsonSerializer.Serialize(changes)
        };
    }

    private static object? Simplify(object? v) => v switch
    {
        null => null,
        Enum en => en.ToString(),
        DateOnly d => d.ToString("yyyy-MM-dd"),
        _ => v
    };
}
