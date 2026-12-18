using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Domain.CustomFields;
using Parley.Crm.Persistence;

namespace Parley.Crm.Readers;

/// <summary>Reads the contact custom field definitions of the current organization, including archived definitions.</summary>
public sealed class CrmAudienceMetadataReader(CrmDbContext dbContext) : ICrmAudienceMetadataReader
{
    public async Task<IReadOnlyDictionary<string, CrmCustomFieldMetadata>> ReadContactCustomFieldsAsync(
        CancellationToken cancellationToken)
    {
        var definitions = await dbContext.CustomFieldDefinitions.AsNoTracking()
            .Where(definition => definition.EntityType == CustomFieldEntityTypes.Contact)
            .Select(definition => new { definition.Key, definition.FieldType, definition.Options, definition.ArchivedAt })
            .ToListAsync(cancellationToken);

        var metadata = new Dictionary<string, CrmCustomFieldMetadata>(definitions.Count, StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            var options = JsonSerializer.Deserialize<List<string>>(definition.Options) ?? [];
            metadata[definition.Key] = new CrmCustomFieldMetadata(
                definition.Key,
                definition.FieldType,
                options,
                definition.ArchivedAt is not null);
        }

        return metadata;
    }
}
