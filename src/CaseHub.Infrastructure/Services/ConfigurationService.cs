using System.Text.Json;
using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>
/// Location "policies": requirement definitions, case types with stages and requirements,
/// arrangement types, volunteer roles and custom fields. Reads need only a registered user;
/// changes need config.manage.
/// </summary>
public class ConfigurationService(AppDb appDb, CurrentUser user)
{
    // ---------------- Reads ----------------

    public async Task<List<RequirementDefinition>> RequirementDefinitionsAsync(bool activeOnly = false)
    {
        await using var db = await appDb.OpenAsync();
        return await db.RequirementDefinitions.AsNoTracking()
            .Where(d => d.LocationId == user.LocationId && (!activeOnly || d.IsActive)).OrderBy(d => d.Name).ToListAsync();
    }

    public async Task<List<CaseType>> CaseTypesAsync(bool activeOnly = false)
    {
        await using var db = await appDb.OpenAsync();
        return await db.CaseTypes.AsNoTracking().Include(t => t.Stages)
            .Where(t => t.LocationId == user.LocationId && (!activeOnly || t.IsActive)).OrderBy(t => t.Name).ToListAsync();
    }

    public async Task<CaseType> CaseTypeAsync(Guid id)
    {
        await using var db = await appDb.OpenAsync();
        var t = await db.CaseTypes.AsNoTracking().AsSplitQuery()
                    .Include(x => x.Stages)
                    .Include(x => x.Requirements).ThenInclude(r => r.RequirementDefinition)
                    .Include(x => x.CloseReasons)
                    .Include(x => x.ArrangementTypes).ThenInclude(a => a.Functions).ThenInclude(f => f.EligibleRole)
                    .Include(x => x.ArrangementTypes).ThenInclude(a => a.Requirements).ThenInclude(r => r.RequirementDefinition)
                    .SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Case type", id);
        user.RequireCurrentLocation(t.LocationId);
        return t;
    }

    public async Task<List<VolunteerRole>> VolunteerRolesAsync()
    {
        await using var db = await appDb.OpenAsync();
        return await db.VolunteerRoles.AsNoTracking().Include(r => r.Requirements).ThenInclude(r => r.RequirementDefinition)
            .Where(r => r.LocationId == user.LocationId).OrderBy(r => r.Name).ToListAsync();
    }

    public async Task<List<CustomFieldDefinition>> CustomFieldsAsync()
    {
        await using var db = await appDb.OpenAsync();
        return await db.CustomFieldDefinitions.AsNoTracking().Where(d => d.LocationId == user.LocationId)
            .OrderBy(d => d.EntityType).ThenBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync();
    }

    // ---------------- Requirement definitions ----------------

    public Task<Guid> SaveRequirementDefinitionAsync(RequirementDefinition input) => EditAsync(async db =>
    {
        Required(input.Name, "Name");
        if (input.ValidityDays is <= 0) throw new DomainException("Validity must be a positive number of days.");
        var d = input.Id == Guid.Empty ? null : await db.RequirementDefinitions.SingleOrDefaultAsync(x => x.Id == input.Id);
        if (d is null) { d = new RequirementDefinition { LocationId = user.LocationId }; db.RequirementDefinitions.Add(d); }
        else user.RequireCurrentLocation(d.LocationId);
        d.Name = input.Name.Trim(); d.Description = Blank(input.Description); d.RequiresDocument = input.RequiresDocument;
        d.RequiresNote = input.RequiresNote; d.ValidityDays = input.ValidityDays; d.InfoLink = Blank(input.InfoLink); d.IsActive = input.IsActive;
        return d.Id;
    });

    // ---------------- Case types ----------------

    public Task<Guid> SaveCaseTypeAsync(Guid id, string name, string? description, SubjectKind subjectKind, bool isActive) => EditAsync(async db =>
    {
        Required(name, "Name");
        var t = id == Guid.Empty ? null : await db.CaseTypes.SingleOrDefaultAsync(x => x.Id == id);
        if (t is null)
        {
            t = new CaseType { LocationId = user.LocationId, SubjectKind = subjectKind };
            db.CaseTypes.Add(t);
            // Every case type needs at least one stage.
            db.CaseStages.Add(new CaseStage { CaseTypeId = t.Id, Name = "Open", SortOrder = 1 });
        }
        else
        {
            user.RequireCurrentLocation(t.LocationId);
            if (t.SubjectKind != subjectKind && await db.Cases.AnyAsync(c => c.CaseTypeId == t.Id))
                throw new DomainException("You cannot change who cases are about once cases exist.");
            t.SubjectKind = subjectKind;
        }
        t.Name = name.Trim(); t.Description = Blank(description); t.IsActive = isActive;
        return t.Id;
    });

    public Task<Guid> AddStageAsync(Guid caseTypeId, string name, int? slaDays) => EditAsync(async db =>
    {
        Required(name, "Stage name");
        var t = await LoadTypeAsync(db, caseTypeId);
        var stage = new CaseStage { CaseTypeId = t.Id, Name = name.Trim(), SlaDays = slaDays, SortOrder = (t.Stages.Max(s => (int?)s.SortOrder) ?? 0) + 1 };
        db.CaseStages.Add(stage);
        return stage.Id;
    });

    public Task UpdateStageAsync(Guid stageId, string name, int? slaDays) => EditAsync(async db =>
    {
        Required(name, "Stage name");
        var s = await db.CaseStages.SingleOrDefaultAsync(x => x.Id == stageId) ?? throw new NotFoundException("Stage", stageId);
        await LoadTypeAsync(db, s.CaseTypeId);
        s.Name = name.Trim(); s.SlaDays = slaDays;
        return s.Id;
    });

    /// <summary>Swap a stage with its neighbour (direction -1 = up, +1 = down).</summary>
    public Task MoveStageAsync(Guid stageId, int direction) => EditAsync(async db =>
    {
        var s = await db.CaseStages.SingleOrDefaultAsync(x => x.Id == stageId) ?? throw new NotFoundException("Stage", stageId);
        var t = await LoadTypeAsync(db, s.CaseTypeId);
        var ordered = t.Stages.OrderBy(x => x.SortOrder).ToList();
        var i = ordered.FindIndex(x => x.Id == stageId);
        var j = i + Math.Sign(direction);
        if (j < 0 || j >= ordered.Count) return s.Id;
        var other = ordered[j];
        // Unique (case_type_id, sort_order): park one value first, saving in between.
        var (a, b) = (s.SortOrder, other.SortOrder);
        s.SortOrder = -1;
        await db.SaveChangesAsync();
        other.SortOrder = a;
        await db.SaveChangesAsync();
        s.SortOrder = b;
        return s.Id;
    });

    public Task DeleteStageAsync(Guid stageId) => EditAsync(async db =>
    {
        var s = await db.CaseStages.SingleOrDefaultAsync(x => x.Id == stageId) ?? throw new NotFoundException("Stage", stageId);
        var t = await LoadTypeAsync(db, s.CaseTypeId);
        if (t.Stages.Count == 1) throw new DomainException("A case type needs at least one stage.");
        if (await db.Cases.AnyAsync(c => c.CurrentStageId == stageId) || await db.CaseStageHistory.AnyAsync(h => h.ToStageId == stageId || h.FromStageId == stageId))
            throw new DomainException("This stage has been used by cases and cannot be deleted. Rename it instead.");
        db.CaseStages.Remove(s);
        return s.Id;
    });

    public Task AddCaseRequirementAsync(Guid caseTypeId, Guid definitionId, CaseRequirementPhase phase, Guid? stageId, bool mandatory) => EditAsync(async db =>
    {
        var t = await LoadTypeAsync(db, caseTypeId);
        await EnsureDefinitionAsync(db, definitionId);
        if (phase == CaseRequirementPhase.Stage != (stageId is not null)) throw new DomainException("Stage requirements must name a stage (and only those).");
        if (stageId is { } sid && t.Stages.All(s => s.Id != sid)) throw new NotFoundException("Stage", sid);
        if (await db.CaseTypeRequirements.AnyAsync(r => r.CaseTypeId == t.Id && r.RequirementDefinitionId == definitionId && r.Phase == phase && r.StageId == stageId))
            throw new DomainException("That requirement is already configured here.");
        var r = new CaseTypeRequirement { CaseTypeId = t.Id, RequirementDefinitionId = definitionId, Phase = phase, StageId = stageId, IsMandatory = mandatory };
        db.CaseTypeRequirements.Add(r);
        return r.Id;
    });

    public Task RemoveCaseRequirementAsync(Guid id) => EditAsync(async db =>
    {
        var r = await db.CaseTypeRequirements.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Requirement", id);
        await LoadTypeAsync(db, r.CaseTypeId);
        db.CaseTypeRequirements.Remove(r);
        return r.Id;
    });

    public Task AddCloseReasonAsync(Guid caseTypeId, string name) => EditAsync(async db =>
    {
        Required(name, "Close reason");
        var t = await LoadTypeAsync(db, caseTypeId);
        var r = new CaseCloseReason { CaseTypeId = t.Id, Name = name.Trim() };
        db.CaseCloseReasons.Add(r);
        return r.Id;
    });

    public Task RemoveCloseReasonAsync(Guid id) => EditAsync(async db =>
    {
        var r = await db.CaseCloseReasons.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Close reason", id);
        await LoadTypeAsync(db, r.CaseTypeId);
        if (await db.Cases.AnyAsync(c => c.CloseReasonId == id)) throw new DomainException("This reason has been used and cannot be removed.");
        db.CaseCloseReasons.Remove(r);
        return r.Id;
    });

    // ---------------- Arrangement types ----------------

    public Task<Guid> SaveArrangementTypeAsync(Guid caseTypeId, Guid id, string name, string? description) => EditAsync(async db =>
    {
        Required(name, "Name");
        var t = await LoadTypeAsync(db, caseTypeId);
        var a = id == Guid.Empty ? null : await db.ArrangementTypes.SingleOrDefaultAsync(x => x.Id == id && x.CaseTypeId == t.Id);
        if (a is null) { a = new ArrangementType { CaseTypeId = t.Id }; db.ArrangementTypes.Add(a); }
        a.Name = name.Trim(); a.Description = Blank(description);
        return a.Id;
    });

    public Task AddFunctionAsync(Guid arrangementTypeId, string name, int min, int? max, Guid? eligibleRoleId) => EditAsync(async db =>
    {
        Required(name, "Function name");
        if (min < 0 || (max is { } mx && mx < min)) throw new DomainException("Maximum must be at least the minimum.");
        var a = await LoadArrangementTypeAsync(db, arrangementTypeId);
        if (eligibleRoleId is { } rid && !await db.VolunteerRoles.AnyAsync(r => r.Id == rid && r.LocationId == user.LocationId))
            throw new NotFoundException("Volunteer role", rid);
        var f = new ArrangementFunction { ArrangementTypeId = a.Id, Name = name.Trim(), MinCount = min, MaxCount = max, EligibleRoleId = eligibleRoleId };
        db.ArrangementFunctions.Add(f);
        return f.Id;
    });

    public Task RemoveFunctionAsync(Guid id) => EditAsync(async db =>
    {
        var f = await db.ArrangementFunctions.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Function", id);
        await LoadArrangementTypeAsync(db, f.ArrangementTypeId);
        if (await db.ArrangementAssignments.AnyAsync(x => x.ArrangementFunctionId == id)) throw new DomainException("This function has been used and cannot be removed.");
        db.ArrangementFunctions.Remove(f);
        return f.Id;
    });

    public Task AddArrangementRequirementAsync(Guid arrangementTypeId, Guid definitionId, ArrangementRequirementPhase phase, int? recurrenceDays) => EditAsync(async db =>
    {
        var a = await LoadArrangementTypeAsync(db, arrangementTypeId);
        await EnsureDefinitionAsync(db, definitionId);
        if (phase == ArrangementRequirementPhase.Monitoring != (recurrenceDays is > 0))
            throw new DomainException("Monitoring requirements need a recurrence in days (and only those).");
        var r = new ArrangementTypeRequirement { ArrangementTypeId = a.Id, RequirementDefinitionId = definitionId, Phase = phase, RecurrenceDays = recurrenceDays };
        db.ArrangementTypeRequirements.Add(r);
        return r.Id;
    });

    public Task RemoveArrangementRequirementAsync(Guid id) => EditAsync(async db =>
    {
        var r = await db.ArrangementTypeRequirements.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Requirement", id);
        await LoadArrangementTypeAsync(db, r.ArrangementTypeId);
        db.ArrangementTypeRequirements.Remove(r);
        return r.Id;
    });

    // ---------------- Volunteer roles ----------------

    public Task<Guid> SaveVolunteerRoleAsync(Guid id, string name, VolunteerRoleScope scope, string? description) => EditAsync(async db =>
    {
        Required(name, "Name");
        var r = id == Guid.Empty ? null : await db.VolunteerRoles.SingleOrDefaultAsync(x => x.Id == id);
        if (r is null) { r = new VolunteerRole { LocationId = user.LocationId, Scope = scope }; db.VolunteerRoles.Add(r); }
        else
        {
            user.RequireCurrentLocation(r.LocationId);
            if (r.Scope != scope && await db.VolunteerRoleApplications.AnyAsync(a => a.VolunteerRoleId == r.Id))
                throw new DomainException("You cannot change the scope once people have applied.");
            r.Scope = scope;
        }
        r.Name = name.Trim(); r.Description = Blank(description);
        return r.Id;
    });

    public Task AddVolunteerRequirementAsync(Guid roleId, Guid definitionId, VolunteerStage stage) => EditAsync(async db =>
    {
        var role = await db.VolunteerRoles.SingleOrDefaultAsync(r => r.Id == roleId) ?? throw new NotFoundException("Volunteer role", roleId);
        user.RequireCurrentLocation(role.LocationId);
        await EnsureDefinitionAsync(db, definitionId);
        if (await db.VolunteerRoleRequirements.AnyAsync(x => x.VolunteerRoleId == roleId && x.RequirementDefinitionId == definitionId))
            throw new DomainException("That requirement is already on this role.");
        var r = new VolunteerRoleRequirement { VolunteerRoleId = roleId, RequirementDefinitionId = definitionId, Stage = stage };
        db.VolunteerRoleRequirements.Add(r);
        return r.Id;
    });

    public Task RemoveVolunteerRequirementAsync(Guid id) => EditAsync(async db =>
    {
        var r = await db.VolunteerRoleRequirements.Include(x => x.RequirementDefinition).SingleOrDefaultAsync(x => x.Id == id)
                ?? throw new NotFoundException("Requirement", id);
        user.RequireCurrentLocation(r.RequirementDefinition!.LocationId);
        db.VolunteerRoleRequirements.Remove(r);
        return r.Id;
    });

    // ---------------- Custom fields ----------------

    public Task<Guid> SaveCustomFieldAsync(Guid id, CustomFieldEntity entity, string name, CustomFieldType type, IEnumerable<string>? options,
        bool required, int sortOrder) => EditAsync(async db =>
    {
        Required(name, "Name");
        var opts = options?.Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList() ?? new List<string>();
        if (type == CustomFieldType.Choice && opts.Count == 0) throw new DomainException("Choice fields need at least one option.");
        var d = id == Guid.Empty ? null : await db.CustomFieldDefinitions.SingleOrDefaultAsync(x => x.Id == id);
        if (d is null) { d = new CustomFieldDefinition { LocationId = user.LocationId, EntityType = entity, FieldType = type }; db.CustomFieldDefinitions.Add(d); }
        else
        {
            user.RequireCurrentLocation(d.LocationId);
            if (d.FieldType != type && await db.CustomFieldValues.AnyAsync(v => v.DefinitionId == d.Id))
                throw new DomainException("You cannot change the type of a field that has values.");
            d.FieldType = type;
        }
        d.Name = name.Trim();
        d.OptionsJson = type == CustomFieldType.Choice ? JsonSerializer.Serialize(opts) : null;
        d.IsRequired = required;
        d.SortOrder = sortOrder;
        return d.Id;
    });

    public Task DeleteCustomFieldAsync(Guid id) => EditAsync(async db =>
    {
        var d = await db.CustomFieldDefinitions.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Custom field", id);
        user.RequireCurrentLocation(d.LocationId);
        db.CustomFieldDefinitions.Remove(d); // values cascade
        return d.Id;
    });

    // ---------------- helpers ----------------

    private async Task<Guid> EditAsync(Func<CaseHubDbContext, Task<Guid>> edit)
    {
        await using var db = await appDb.OpenAsync(Permissions.ConfigManage);
        var id = await edit(db);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("Duplicate entry") == true)
        {
            throw new DomainException("An item with that name already exists.");
        }
        return id;
    }

    private async Task<CaseType> LoadTypeAsync(CaseHubDbContext db, Guid caseTypeId)
    {
        var t = await db.CaseTypes.Include(x => x.Stages).SingleOrDefaultAsync(x => x.Id == caseTypeId) ?? throw new NotFoundException("Case type", caseTypeId);
        user.RequireCurrentLocation(t.LocationId);
        return t;
    }

    private async Task<ArrangementType> LoadArrangementTypeAsync(CaseHubDbContext db, Guid id)
    {
        var a = await db.ArrangementTypes.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Arrangement type", id);
        await LoadTypeAsync(db, a.CaseTypeId);
        return a;
    }

    private async Task EnsureDefinitionAsync(CaseHubDbContext db, Guid id)
    {
        if (!await db.RequirementDefinitions.AnyAsync(d => d.Id == id && d.LocationId == user.LocationId))
            throw new NotFoundException("Requirement", id);
    }

    private static void Required(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new DomainException($"{field} is required.");
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
