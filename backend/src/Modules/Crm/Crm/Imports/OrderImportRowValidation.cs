namespace Parley.Crm.Imports;

/// <summary>Result of validating the field values of one order row.</summary>
public sealed record OrderImportRowValidation(OrderImportRowValues? Values, IReadOnlyList<Parley.SharedKernel.Results.FieldError> Errors);
