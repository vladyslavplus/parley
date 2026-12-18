namespace Parley.Crm.Contracts.Audience;

/// <summary>Definition metadata of one contact custom field used to validate and compile audience filters.</summary>
/// <param name="Key">Definition key.</param>
/// <param name="FieldType">One of <see cref="CrmCustomFieldTypes"/>.</param>
/// <param name="Options">Allowed values of a select field.</param>
/// <param name="IsArchived">True when the definition is archived and accepts no new values.</param>
public sealed record CrmCustomFieldMetadata(
    string Key,
    string FieldType,
    IReadOnlyList<string> Options,
    bool IsArchived);
