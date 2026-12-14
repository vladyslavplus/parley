namespace Parley.Crm.Imports;

/// <summary>Validated values of one order CSV row.</summary>
public sealed record OrderImportRowValues(
    string ExternalRef,
    DateTime OrderedAtUtc,
    decimal TotalAmount,
    int LineCount,
    bool IsCancellation,
    string? ContactExternalRef,
    string? ContactEmail,
    string? ContactEmailNormalized);
