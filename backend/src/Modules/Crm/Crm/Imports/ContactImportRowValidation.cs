namespace Parley.Crm.Imports;

/// <summary>Result of validating the field values of one contact row.</summary>
public sealed record ContactImportRowValidation(ContactImportRowValues? Values, IReadOnlyList<Parley.SharedKernel.Results.FieldError> Errors);
