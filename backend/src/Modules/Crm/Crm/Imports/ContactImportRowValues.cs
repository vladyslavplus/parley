using System.Text.Json;

namespace Parley.Crm.Imports;

/// <summary>Validated values of one contact CSV row.</summary>
public sealed record ContactImportRowValues(
    string FirstName,
    string? LastName,
    string? Email,
    string? EmailNormalized,
    string? Phone,
    string? JobTitle,
    string? Country,
    string? City,
    string? ExternalRef,
    IReadOnlyDictionary<string, JsonElement> CustomFields);
