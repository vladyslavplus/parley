using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Crm.Shared.Text;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Imports;

/// <summary>
/// Classifies CSV rows against the database under one requester scope and the same in-file
/// duplicate rules. Preview runs it read-only; the background job runs it tracked and then applies
/// the decisions, so both agree on create, update, skip and error outcomes. Each batch preloads the
/// contacts, deleted external references and order references it needs in a few chunk queries.
/// </summary>
public sealed class CrmImportClassifier(
    CrmImportPlan plan,
    CrmDbContext dbContext,
    DataScope scope,
    TimeProvider timeProvider,
    IOptions<CrmOrderOptions> orderOptions)
{
    private readonly HashSet<string> _seenEmails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenContactRefs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenOrderRefs = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<CrmImportRowDecision>> ClassifyBatchAsync(
        IReadOnlyList<CsvRow> rows,
        bool track,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var parsed = new List<(CsvRow Row, Dictionary<string, string> Fields)>(rows.Count);
        foreach (var row in rows)
        {
            parsed.Add((row, plan.ReadValues(row)));
        }

        var decisions = new List<CrmImportRowDecision>(rows.Count);
        if (string.Equals(plan.Kind, CrmImportKinds.Contacts, StringComparison.Ordinal))
        {
            var emailSet = new HashSet<string>(StringComparer.Ordinal);
            var refSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in parsed)
            {
                var email = TextValues.NormalizeEmail(entry.Fields.GetValueOrDefault(CrmImportFields.Email));
                if (email is not null)
                {
                    emailSet.Add(email);
                }

                var externalRef = TextValues.Optional(entry.Fields.GetValueOrDefault(CrmImportFields.ExternalRef));
                if (externalRef is not null)
                {
                    refSet.Add(externalRef);
                }
            }

            var emails = emailSet.ToList();
            var refs = refSet.ToList();
            var liveContacts = await LoadLiveContactsAsync(emails, refs, track, cancellationToken);
            var liveByEmail = BuildContactLookup(liveContacts, contact => contact.EmailNormalized);
            var liveByRef = BuildContactLookup(
                liveContacts.Where(contact => string.Equals(contact.Source, ContactSources.CsvImport, StringComparison.Ordinal)),
                contact => contact.ExternalRef);
            var deletedRefIds = await LoadDeletedContactRefIdsAsync(refs, cancellationToken);
            foreach (var entry in parsed)
            {
                decisions.Add(ClassifyContact(entry.Row, entry.Fields, track, liveByEmail, liveByRef, deletedRefIds));
            }
        }
        else
        {
            var contactRefSet = new HashSet<string>(StringComparer.Ordinal);
            var contactEmailSet = new HashSet<string>(StringComparer.Ordinal);
            var orderRefSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in parsed)
            {
                var contactRef = TextValues.Optional(entry.Fields.GetValueOrDefault(CrmImportFields.ContactExternalRef));
                if (contactRef is not null)
                {
                    contactRefSet.Add(contactRef);
                }

                var contactEmail = TextValues.NormalizeEmail(entry.Fields.GetValueOrDefault(CrmImportFields.ContactEmail));
                if (contactEmail is not null)
                {
                    contactEmailSet.Add(contactEmail);
                }

                var orderRef = TextValues.Optional(entry.Fields.GetValueOrDefault(CrmImportFields.ExternalRef));
                if (orderRef is not null)
                {
                    orderRefSet.Add(orderRef);
                }
            }

            var contactRefs = contactRefSet.ToList();
            var contactEmails = contactEmailSet.ToList();
            var orderRefs = orderRefSet.ToList();
            var contacts = await LoadOrderContactsAsync(contactRefs, contactEmails, track, cancellationToken);
            var contactsByRef = BuildContactLookup(contacts, contact => contact.ExternalRef);
            var contactsByEmail = BuildContactLookup(contacts, contact => contact.EmailNormalized);
            var existingOrderRefs = await LoadExistingOrderRefsAsync(orderRefs, cancellationToken);
            foreach (var entry in parsed)
            {
                decisions.Add(ClassifyOrder(entry.Row, entry.Fields, track, contactsByRef, contactsByEmail, existingOrderRefs));
            }
        }

        return decisions;
    }

    private CrmImportRowDecision ClassifyContact(
        CsvRow row,
        Dictionary<string, string> fields,
        bool track,
        IReadOnlyDictionary<string, List<Contact>> liveByEmail,
        IReadOnlyDictionary<string, List<Contact>> liveByRef,
        IReadOnlyDictionary<string, Guid> deletedRefIds)
    {
        var identifier = ContactIdentifier(fields);
        var errors = new List<FieldError>();

        var rawEmail = TextValues.NormalizeEmail(fields.GetValueOrDefault(CrmImportFields.Email));
        var rawRef = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ExternalRef));
        if (rawEmail is not null && !_seenEmails.Add(rawEmail))
        {
            errors.Add(new FieldError(CrmImportFields.Email, CrmErrorCodes.ImportDuplicateInFile));
        }

        if (rawRef is not null && !_seenContactRefs.Add(rawRef))
        {
            errors.Add(new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportDuplicateInFile));
        }

        var validation = CrmImportRowValidation.ValidateContact(fields, plan.CustomFieldDefinitionsByKey);
        errors.AddRange(validation.Errors);
        if (errors.Count > 0)
        {
            return ErrorDecision(row, identifier, errors);
        }

        var values = validation.Values!;
        var email = values.EmailNormalized;
        var externalRef = values.ExternalRef;
        var matches = FindContactMatches(email, externalRef, liveByEmail, liveByRef);

        if (matches.Count > 1)
        {
            var field = email is not null && matches.Any(match => match.EmailNormalized == email)
                ? CrmImportFields.Email
                : CrmImportFields.ExternalRef;
            return ErrorDecision(row, identifier, [new FieldError(field, CrmErrorCodes.ImportContactAmbiguous)]);
        }

        if (matches.Count == 1)
        {
            var match = matches[0];
            var matchedByEmail = email is not null && string.Equals(match.EmailNormalized, email, StringComparison.Ordinal);
            var matchedField = matchedByEmail ? CrmImportFields.Email : CrmImportFields.ExternalRef;
            if (!IsContactVisible(match, scope))
            {
                return ErrorDecision(row, identifier, [new FieldError(matchedField, CrmErrorCodes.ImportContactOutOfScope)]);
            }

            if (string.Equals(plan.DuplicateMode, CrmImportDuplicateModes.Skip, StringComparison.Ordinal))
            {
                return new CrmImportRowDecision(
                    row.RowNumber,
                    CrmImportRowActions.Skip,
                    identifier,
                    values,
                    null,
                    null,
                    null,
                    []);
            }

            if (externalRef is not null
                && string.Equals(match.Source, ContactSources.CsvImport, StringComparison.Ordinal)
                && deletedRefIds.TryGetValue(externalRef, out var deletedHolderId)
                && deletedHolderId != match.Id)
            {
                return ErrorDecision(row, identifier, [new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportContactDeleted)]);
            }

            if (values.EmailNormalized is not null && IsEmailTakenByOther(liveByEmail, values.EmailNormalized, match.Id))
            {
                return ErrorDecision(row, identifier, [new FieldError(CrmImportFields.Email, CrmErrorCodes.ContactEmailTaken)]);
            }

            var merged = CrmImportRowValidation.MergeCustomFieldsForUpdate(
                plan.CustomFieldDefinitions,
                match.CustomFields,
                values.CustomFields);
            if (!merged.IsSuccess)
            {
                return ErrorDecision(row, identifier, CustomFieldErrors(merged.Error!));
            }

            return new CrmImportRowDecision(
                row.RowNumber,
                CrmImportRowActions.Update,
                identifier,
                values,
                null,
                track ? match : null,
                merged.Value,
                []);
        }

        if (externalRef is not null && deletedRefIds.ContainsKey(externalRef))
        {
            return ErrorDecision(row, identifier, [new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportContactDeleted)]);
        }

        var created = CrmImportRowValidation.MergeCustomFieldsForCreate(plan.CustomFieldDefinitions, values.CustomFields);
        if (!created.IsSuccess)
        {
            return ErrorDecision(row, identifier, CustomFieldErrors(created.Error!));
        }

        return new CrmImportRowDecision(
            row.RowNumber,
            CrmImportRowActions.Create,
            identifier,
            values,
            null,
            null,
            created.Value,
            []);
    }

    private CrmImportRowDecision ClassifyOrder(
        CsvRow row,
        Dictionary<string, string> fields,
        bool track,
        IReadOnlyDictionary<string, List<Contact>> contactsByRef,
        IReadOnlyDictionary<string, List<Contact>> contactsByEmail,
        IReadOnlySet<string> existingOrderRefs)
    {
        var identifier = OrderIdentifier(fields);
        var errors = new List<FieldError>();

        var rawRef = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ExternalRef));
        if (rawRef is not null && !_seenOrderRefs.Add(rawRef))
        {
            errors.Add(new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportDuplicateInFile));
        }

        var validation = CrmImportRowValidation.ValidateOrder(
            fields,
            timeProvider.GetUtcNow(),
            orderOptions.Value.FutureTolerance);
        errors.AddRange(validation.Errors);
        if (errors.Count > 0)
        {
            return ErrorDecision(row, identifier, errors);
        }

        var values = validation.Values!;
        var contactField = values.ContactExternalRef is not null
            ? CrmImportFields.ContactExternalRef
            : CrmImportFields.ContactEmail;
        IReadOnlyList<Contact> contacts;
        if (values.ContactExternalRef is not null)
        {
            contacts = contactsByRef.TryGetValue(values.ContactExternalRef, out var refMatches) ? refMatches : [];
        }
        else
        {
            contacts = contactsByEmail.TryGetValue(values.ContactEmailNormalized!, out var emailMatches) ? emailMatches : [];
        }

        if (contacts.Count == 0)
        {
            return ErrorDecision(row, identifier, [new FieldError(contactField, CrmErrorCodes.ImportContactNotFound)]);
        }

        if (contacts.Count > 1)
        {
            return ErrorDecision(row, identifier, [new FieldError(contactField, CrmErrorCodes.ImportContactAmbiguous)]);
        }

        if (existingOrderRefs.Contains(values.ExternalRef))
        {
            return new CrmImportRowDecision(
                row.RowNumber,
                CrmImportRowActions.Skip,
                identifier,
                null,
                values,
                null,
                null,
                []);
        }

        return new CrmImportRowDecision(
            row.RowNumber,
            CrmImportRowActions.Create,
            identifier,
            null,
            values,
            track ? contacts[0] : null,
            null,
            []);
    }

    private async Task<List<Contact>> LoadLiveContactsAsync(
        List<string> emails,
        List<string> refs,
        bool track,
        CancellationToken cancellationToken)
    {
        if (emails.Count == 0 && refs.Count == 0)
        {
            return [];
        }

        var query = (track ? dbContext.Contacts : dbContext.Contacts.AsNoTracking())
            .Where(contact => contact.DeletedAt == null);
        if (emails.Count > 0 && refs.Count > 0)
        {
            return await query
                .Where(contact =>
                    (contact.EmailNormalized != null && emails.Contains(contact.EmailNormalized))
                    || (contact.Source == ContactSources.CsvImport
                        && contact.ExternalRef != null
                        && refs.Contains(contact.ExternalRef)))
                .ToListAsync(cancellationToken);
        }

        if (emails.Count > 0)
        {
            return await query
                .Where(contact => contact.EmailNormalized != null && emails.Contains(contact.EmailNormalized))
                .ToListAsync(cancellationToken);
        }

        return await query
            .Where(contact => contact.Source == ContactSources.CsvImport
                && contact.ExternalRef != null
                && refs.Contains(contact.ExternalRef))
            .ToListAsync(cancellationToken);
    }

    private async Task<Dictionary<string, Guid>> LoadDeletedContactRefIdsAsync(
        List<string> refs,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
        if (refs.Count == 0)
        {
            return result;
        }

        var rows = await dbContext.Contacts.AsNoTracking()
            .Where(contact => contact.DeletedAt != null
                && contact.Source == ContactSources.CsvImport
                && contact.ExternalRef != null
                && refs.Contains(contact.ExternalRef))
            .Select(contact => new { contact.Id, contact.ExternalRef })
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            result[row.ExternalRef!] = row.Id;
        }

        return result;
    }

    private async Task<List<Contact>> LoadOrderContactsAsync(
        List<string> refs,
        List<string> emails,
        bool track,
        CancellationToken cancellationToken)
    {
        if (refs.Count == 0 && emails.Count == 0)
        {
            return [];
        }

        var query = ContactScopeFilter.Apply(track ? dbContext.Contacts : dbContext.Contacts.AsNoTracking(), scope);
        if (refs.Count > 0 && emails.Count > 0)
        {
            return await query
                .Where(contact =>
                    (contact.ExternalRef != null && refs.Contains(contact.ExternalRef))
                    || (contact.EmailNormalized != null && emails.Contains(contact.EmailNormalized)))
                .ToListAsync(cancellationToken);
        }

        if (refs.Count > 0)
        {
            return await query
                .Where(contact => contact.ExternalRef != null && refs.Contains(contact.ExternalRef))
                .ToListAsync(cancellationToken);
        }

        return await query
            .Where(contact => contact.EmailNormalized != null && emails.Contains(contact.EmailNormalized))
            .ToListAsync(cancellationToken);
    }

    private async Task<HashSet<string>> LoadExistingOrderRefsAsync(
        List<string> orderRefs,
        CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (orderRefs.Count == 0)
        {
            return result;
        }

        var existing = await dbContext.Orders.AsNoTracking()
            .Where(order => order.Source == OrderSources.CsvImport && orderRefs.Contains(order.ExternalRef))
            .Select(order => order.ExternalRef)
            .ToListAsync(cancellationToken);
        foreach (var externalRef in existing)
        {
            result.Add(externalRef);
        }

        return result;
    }

    private static Dictionary<string, List<Contact>> BuildContactLookup(
        IEnumerable<Contact> contacts,
        Func<Contact, string?> keySelector)
    {
        var lookup = new Dictionary<string, List<Contact>>(StringComparer.Ordinal);
        foreach (var contact in contacts)
        {
            var key = keySelector(contact);
            if (key is null)
            {
                continue;
            }

            if (!lookup.TryGetValue(key, out var matches))
            {
                matches = [];
                lookup[key] = matches;
            }

            matches.Add(contact);
        }

        return lookup;
    }

    private static List<Contact> FindContactMatches(
        string? email,
        string? externalRef,
        IReadOnlyDictionary<string, List<Contact>> liveByEmail,
        IReadOnlyDictionary<string, List<Contact>> liveByRef)
    {
        var matches = new List<Contact>();
        if (email is not null && liveByEmail.TryGetValue(email, out var emailMatches))
        {
            matches.AddRange(emailMatches);
        }

        if (externalRef is not null && liveByRef.TryGetValue(externalRef, out var refMatches))
        {
            foreach (var contact in refMatches)
            {
                if (!matches.Any(existing => existing.Id == contact.Id))
                {
                    matches.Add(contact);
                }
            }
        }

        return matches;
    }

    private static bool IsEmailTakenByOther(
        IReadOnlyDictionary<string, List<Contact>> liveByEmail,
        string email,
        Guid matchId) =>
        liveByEmail.TryGetValue(email, out var holders) && holders.Any(other => other.Id != matchId);

    private static bool IsContactVisible(Contact contact, DataScope dataScope) => dataScope.Level switch
    {
        DataScopeLevel.Organization => true,
        DataScopeLevel.Own or DataScopeLevel.Team => contact.OwnerUserId is { } owner
            && dataScope.OwnerUserIds?.Contains(owner) == true,
        _ => false,
    };

    private static IReadOnlyList<FieldError> CustomFieldErrors(Error error) =>
        error.FieldErrors is { Count: > 0 }
            ? error.FieldErrors
                .Select(fieldError => new FieldError(
                    CrmImportFields.FromCustomFieldErrorPath(fieldError.Field),
                    fieldError.Code,
                    fieldError.Parameters))
                .ToList()
            : [new FieldError(CrmImportFields.CustomFieldPrefix, CrmErrorCodes.CustomFieldTypeMismatch)];

    private static CrmImportRowDecision ErrorDecision(CsvRow row, string identifier, IReadOnlyList<FieldError> errors) =>
        new(row.RowNumber, CrmImportRowActions.Error, identifier, null, null, null, null, errors);

    private string ContactIdentifier(IReadOnlyDictionary<string, string> fields)
    {
        var email = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.Email));
        if (email is not null)
        {
            return email;
        }

        var externalRef = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ExternalRef));
        if (externalRef is not null)
        {
            return externalRef;
        }

        var name = $"{fields.GetValueOrDefault(CrmImportFields.FirstName)?.Trim()} {fields.GetValueOrDefault(CrmImportFields.LastName)?.Trim()}".Trim();
        return name.Length > 0 ? name : string.Empty;
    }

    private static string OrderIdentifier(IReadOnlyDictionary<string, string> fields)
    {
        var externalRef = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ExternalRef));
        if (externalRef is not null)
        {
            return externalRef;
        }

        var contactRef = TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ContactExternalRef));
        if (contactRef is not null)
        {
            return contactRef;
        }

        return TextValues.Optional(fields.GetValueOrDefault(CrmImportFields.ContactEmail)) ?? string.Empty;
    }
}
