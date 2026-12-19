namespace Parley.Crm.Contracts.Audience;

/// <summary>Reads the contact custom field definitions of the current organization for audience validation.</summary>
public interface ICrmAudienceMetadataReader
{
    /// <summary>Every contact custom field definition keyed by its key, including archived definitions.</summary>
    Task<IReadOnlyDictionary<string, CrmCustomFieldMetadata>> ReadContactCustomFieldsAsync(CancellationToken cancellationToken);
}
