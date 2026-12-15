using Parley.Crm.Domain.Contacts;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Imports;

/// <summary>
/// Classification of one CSV row: its preview action, parsed values, matched tracked contact
/// when the job needs it, merged custom fields JSON and any row field errors.
/// </summary>
public sealed record CrmImportRowDecision(
    int RowNumber,
    string Action,
    string Identifier,
    ContactImportRowValues? ContactValues,
    OrderImportRowValues? OrderValues,
    Contact? Contact,
    string? CustomFieldsJson,
    IReadOnlyList<FieldError> Errors);
