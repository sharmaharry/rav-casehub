using System.Globalization;
using System.Text.Json;
using CaseHub.Domain;
using CaseHub.Domain.Entities;
using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Infrastructure.Services;

/// <summary>People, households, contact details, relationships and custom fields.</summary>
public class DirectoryService(AppDb appDb, CurrentUser user)
{
    public async Task<List<HouseholdSummary>> SearchHouseholdsAsync(string? search, int take = 100)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryView);
        var q = db.Households.AsNoTracking().Where(h => h.LocationId == user.LocationId && h.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(h => h.Name.Contains(s) || h.Members.Any(m => m.Person!.FirstName.Contains(s) || m.Person.LastName.Contains(s)));
        }
        return await q.OrderBy(h => h.Name).Take(take)
            .Select(h => new HouseholdSummary(h.Id, h.Name,
                h.PrimaryContact == null ? null : h.PrimaryContact.FirstName + " " + h.PrimaryContact.LastName,
                h.Members.Count,
                db.Cases.Count(c => c.HouseholdId == h.Id && c.Status == CaseStatus.Open)))
            .ToListAsync();
    }

    public async Task<List<Person>> SearchPeopleAsync(string? search, int take = 50)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryView);
        var q = db.People.AsNoTracking().Where(p => p.LocationId == user.LocationId && p.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(p => p.FirstName.Contains(s) || p.LastName.Contains(s) || (p.PreferredName != null && p.PreferredName.Contains(s)));
        }
        return await q.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).Take(take).ToListAsync();
    }

    public async Task<Household> GetHouseholdAsync(Guid id)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryView);
        var h = await db.Households.AsNoTracking().AsSplitQuery()
                    .Include(x => x.Members).ThenInclude(m => m.Person!).ThenInclude(p => p.PhoneNumbers)
                    .Include(x => x.Members).ThenInclude(m => m.Person!).ThenInclude(p => p.EmailAddresses)
                    .Include(x => x.Members).ThenInclude(m => m.Person!).ThenInclude(p => p.Addresses)
                    .Include(x => x.Members).ThenInclude(m => m.Person!).ThenInclude(p => p.Relationships).ThenInclude(r => r.RelatedPerson)
                    .SingleOrDefaultAsync(x => x.Id == id)
                ?? throw new NotFoundException("Household", id);
        user.RequireCurrentLocation(h.LocationId);
        return h;
    }

    public async Task<Person> GetPersonAsync(Guid id)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryView);
        var p = await db.People.AsNoTracking().AsSplitQuery()
                    .Include(x => x.PhoneNumbers).Include(x => x.EmailAddresses).Include(x => x.Addresses)
                    .Include(x => x.Memberships).ThenInclude(m => m.Household)
                    .Include(x => x.Relationships).ThenInclude(r => r.RelatedPerson)
                    .SingleOrDefaultAsync(x => x.Id == id)
                ?? throw new NotFoundException("Person", id);
        user.RequireCurrentLocation(p.LocationId);
        return p;
    }

    /// <summary>Creates a household with its first adult as primary contact.</summary>
    public async Task<Guid> CreateHouseholdAsync(string? householdName, PersonInput primary)
    {
        Validate(primary);
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var person = NewPerson(primary);
        var household = new Household
        {
            LocationId = user.LocationId,
            Name = string.IsNullOrWhiteSpace(householdName) ? $"{primary.LastName.Trim()} household" : householdName.Trim(),
            PrimaryContactPersonId = person.Id,
            CreatedBy = user.UserId
        };
        db.People.Add(person);
        db.Households.Add(household);
        db.HouseholdMembers.Add(new HouseholdMember { HouseholdId = household.Id, PersonId = person.Id, MemberType = MemberType.Adult });
        await db.SaveChangesAsync();
        return household.Id;
    }

    /// <summary>Creates a standalone person (e.g. the subject of a person-level case).</summary>
    public async Task<Guid> CreatePersonAsync(PersonInput input)
    {
        Validate(input);
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var person = NewPerson(input);
        db.People.Add(person);
        await db.SaveChangesAsync();
        return person.Id;
    }

    public async Task<Guid> AddMemberAsync(Guid householdId, PersonInput input, MemberType memberType)
    {
        Validate(input);
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var h = await db.Households.SingleOrDefaultAsync(x => x.Id == householdId) ?? throw new NotFoundException("Household", householdId);
        user.RequireCurrentLocation(h.LocationId);
        var person = NewPerson(input);
        db.People.Add(person);
        db.HouseholdMembers.Add(new HouseholdMember { HouseholdId = h.Id, PersonId = person.Id, MemberType = memberType });
        await db.SaveChangesAsync();
        return person.Id;
    }

    public async Task RemoveMemberAsync(Guid householdId, Guid personId)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var h = await db.Households.Include(x => x.Members).SingleOrDefaultAsync(x => x.Id == householdId)
                ?? throw new NotFoundException("Household", householdId);
        user.RequireCurrentLocation(h.LocationId);
        if (h.PrimaryContactPersonId == personId) throw new DomainException("Choose a different primary contact first.");
        var m = h.Members.SingleOrDefault(x => x.PersonId == personId) ?? throw new NotFoundException("Member", personId);
        db.HouseholdMembers.Remove(m);
        await db.SaveChangesAsync();
    }

    public async Task UpdateHouseholdAsync(Guid id, string name, Guid? primaryContactPersonId)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Household name is required.");
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var h = await db.Households.Include(x => x.Members).SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Household", id);
        user.RequireCurrentLocation(h.LocationId);
        if (primaryContactPersonId is { } pc && h.Members.All(m => m.PersonId != pc))
            throw new DomainException("The primary contact must be a member of the household.");
        h.Name = name.Trim();
        h.PrimaryContactPersonId = primaryContactPersonId;
        await db.SaveChangesAsync();
    }

    public async Task UpdatePersonAsync(Guid id, PersonInput input, string? concerns)
    {
        Validate(input);
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var p = await db.People.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Person", id);
        user.RequireCurrentLocation(p.LocationId);
        p.FirstName = input.FirstName.Trim();
        p.LastName = input.LastName.Trim();
        p.PreferredName = Blank(input.PreferredName);
        p.DateOfBirth = input.DateOfBirth;
        p.Gender = Blank(input.Gender);
        p.Concerns = Blank(concerns);
        await db.SaveChangesAsync();
    }

    public async Task AddPhoneAsync(Guid personId, string number, PhoneType type, bool preferred) =>
        await EditPersonAsync(personId, (db, p) =>
        {
            if (string.IsNullOrWhiteSpace(number)) throw new DomainException("Enter a phone number.");
            if (preferred) foreach (var x in db.PhoneNumbers.Where(x => x.PersonId == personId)) x.IsPreferred = false;
            db.PhoneNumbers.Add(new PhoneNumber { PersonId = personId, Number = number.Trim(), PhoneType = type, IsPreferred = preferred });
        });

    public async Task AddEmailAsync(Guid personId, string address, EmailType type, bool preferred) =>
        await EditPersonAsync(personId, (db, p) =>
        {
            if (string.IsNullOrWhiteSpace(address) || !address.Contains('@')) throw new DomainException("Enter a valid e-mail address.");
            if (preferred) foreach (var x in db.EmailAddresses.Where(x => x.PersonId == personId)) x.IsPreferred = false;
            db.EmailAddresses.Add(new EmailAddress { PersonId = personId, Address = address.Trim(), EmailType = type, IsPreferred = preferred });
        });

    public async Task AddAddressAsync(Guid personId, Address address) =>
        await EditPersonAsync(personId, (db, p) =>
        {
            if (string.IsNullOrWhiteSpace(address.Line1)) throw new DomainException("Address line 1 is required.");
            foreach (var x in db.Addresses.Where(x => x.PersonId == personId && x.IsCurrent)) x.IsCurrent = false;
            address.Id = Guid.NewGuid();
            address.PersonId = personId;
            address.IsCurrent = true;
            db.Addresses.Add(address);
        });

    public async Task RemoveContactAsync(Guid personId, Guid contactId) =>
        await EditPersonAsync(personId, (db, p) =>
        {
            var phone = db.PhoneNumbers.SingleOrDefault(x => x.Id == contactId && x.PersonId == personId);
            if (phone is not null) { db.PhoneNumbers.Remove(phone); return; }
            var email = db.EmailAddresses.SingleOrDefault(x => x.Id == contactId && x.PersonId == personId);
            if (email is not null) { db.EmailAddresses.Remove(email); return; }
            var addr = db.Addresses.SingleOrDefault(x => x.Id == contactId && x.PersonId == personId);
            if (addr is not null) { db.Addresses.Remove(addr); return; }
            throw new NotFoundException("Contact", contactId);
        });

    public async Task AddRelationshipAsync(Guid personId, Guid relatedPersonId, string type, bool legalCustody, bool canConsent) =>
        await EditPersonAsync(personId, (db, p) =>
        {
            if (personId == relatedPersonId) throw new DomainException("A person cannot be related to themselves.");
            if (string.IsNullOrWhiteSpace(type)) throw new DomainException("Choose a relationship type.");
            var related = db.People.SingleOrDefault(x => x.Id == relatedPersonId) ?? throw new NotFoundException("Person", relatedPersonId);
            user.RequireCurrentLocation(related.LocationId);
            db.PersonRelationships.Add(new PersonRelationship
            {
                PersonId = personId, RelatedPersonId = relatedPersonId, RelationshipType = type.Trim(),
                HasLegalCustody = legalCustody, CanConsent = canConsent
            });
        });

    public async Task DeactivatePersonAsync(Guid personId) =>
        await EditPersonAsync(personId, (db, p) => p.IsActive = false);

    // ---- Custom fields ----

    public async Task<List<CustomFieldEntry>> GetCustomFieldsAsync(CustomFieldEntity entity, Guid entityId)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryView);
        var defs = await db.CustomFieldDefinitions.AsNoTracking()
            .Where(d => d.LocationId == user.LocationId && d.EntityType == entity).OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync();
        var ids = defs.Select(d => d.Id).ToList();
        var values = await db.CustomFieldValues.AsNoTracking().Where(v => v.EntityId == entityId && ids.Contains(v.DefinitionId)).ToListAsync();
        return defs.Select(d => new CustomFieldEntry(d, values.SingleOrDefault(v => v.DefinitionId == d.Id))).ToList();
    }

    /// <summary>Sets a custom field from user-entered text, parsing it for the field's type.</summary>
    public async Task SetCustomFieldAsync(Guid definitionId, Guid entityId, string? raw)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var def = await db.CustomFieldDefinitions.SingleOrDefaultAsync(d => d.Id == definitionId && d.LocationId == user.LocationId)
                  ?? throw new NotFoundException("Custom field", definitionId);
        var subjectType = def.EntityType switch
        {
            CustomFieldEntity.Person => SubjectType.Person,
            CustomFieldEntity.Household => SubjectType.Household,
            _ => SubjectType.Case
        };
        await Subjects.EnsureInLocationAsync(db, user, subjectType, entityId);

        var value = await db.CustomFieldValues.SingleOrDefaultAsync(v => v.DefinitionId == definitionId && v.EntityId == entityId);
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (def.IsRequired) throw new DomainException($"'{def.Name}' is required.");
            if (value is not null) db.CustomFieldValues.Remove(value);
            await db.SaveChangesAsync();
            return;
        }

        value ??= db.CustomFieldValues.Add(new CustomFieldValue { DefinitionId = definitionId, EntityId = entityId }).Entity;
        value.ValueText = null; value.ValueNumber = null; value.ValueDate = null; value.ValueBool = null;
        raw = raw.Trim();
        switch (def.FieldType)
        {
            case CustomFieldType.Text:
                value.ValueText = raw; break;
            case CustomFieldType.Number:
                value.ValueNumber = decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
                    ? n : throw new DomainException($"'{def.Name}' must be a number."); break;
            case CustomFieldType.Date:
                value.ValueDate = DateOnly.TryParse(raw, CultureInfo.GetCultureInfo("en-GB"), out var d)
                    ? d : throw new DomainException($"'{def.Name}' must be a date."); break;
            case CustomFieldType.Boolean:
                value.ValueBool = raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw.Equals("yes", StringComparison.OrdinalIgnoreCase); break;
            case CustomFieldType.Choice:
                var options = def.OptionsJson is null ? new List<string>() : JsonSerializer.Deserialize<List<string>>(def.OptionsJson) ?? new List<string>();
                if (!options.Contains(raw)) throw new DomainException($"'{raw}' is not an option for '{def.Name}'.");
                value.ValueText = raw; break;
        }
        await db.SaveChangesAsync();
    }

    // ---- helpers ----

    private async Task EditPersonAsync(Guid personId, Action<CaseHubDbContext, Person> edit)
    {
        await using var db = await appDb.OpenAsync(Permissions.DirectoryEdit);
        var p = await db.People.SingleOrDefaultAsync(x => x.Id == personId) ?? throw new NotFoundException("Person", personId);
        user.RequireCurrentLocation(p.LocationId);
        edit(db, p);
        await db.SaveChangesAsync();
    }

    private Person NewPerson(PersonInput i)
    {
        var p = new Person
        {
            LocationId = user.LocationId, FirstName = i.FirstName.Trim(), LastName = i.LastName.Trim(),
            PreferredName = Blank(i.PreferredName), DateOfBirth = i.DateOfBirth, Gender = Blank(i.Gender), CreatedBy = user.UserId
        };
        if (!string.IsNullOrWhiteSpace(i.Phone))
            p.PhoneNumbers.Add(new PhoneNumber { PersonId = p.Id, Number = i.Phone.Trim(), IsPreferred = true });
        if (!string.IsNullOrWhiteSpace(i.Email))
            p.EmailAddresses.Add(new EmailAddress { PersonId = p.Id, Address = i.Email.Trim(), IsPreferred = true });
        return p;
    }

    private static void Validate(PersonInput i)
    {
        if (string.IsNullOrWhiteSpace(i.FirstName) || string.IsNullOrWhiteSpace(i.LastName))
            throw new DomainException("First and last name are required.");
        if (i.DateOfBirth is { } dob && dob > DateOnly.FromDateTime(DateTime.UtcNow))
            throw new DomainException("Date of birth cannot be in the future.");
        if (!string.IsNullOrWhiteSpace(i.Email) && !i.Email.Contains('@'))
            throw new DomainException("Enter a valid e-mail address.");
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
