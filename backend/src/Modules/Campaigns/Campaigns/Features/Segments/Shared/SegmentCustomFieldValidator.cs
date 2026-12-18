using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Segments;
using Parley.Crm.Contracts.Audience;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>
/// Validates the custom field filters of a segment against the organization's contact custom field definitions: the key
/// must exist, the operator must fit the field type and the value must parse for that type. Archived definitions are
/// rejected for new filters and tolerated when editing or previewing an existing segment.
/// </summary>
public sealed class SegmentCustomFieldValidator(ICrmAudienceMetadataReader metadataReader)
{
    public async Task<Error?> ValidateAsync(
        SegmentDefinition definition,
        bool allowArchived,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var filters = SegmentAudienceRules.CollectCustomFieldFilters(definition);
        if (filters.Count == 0)
        {
            return null;
        }

        var metadata = await metadataReader.ReadContactCustomFieldsAsync(cancellationToken);
        foreach (var filter in filters)
        {
            var key = filter?.Key?.Trim().ToLowerInvariant();
            if (key is null || !metadata.TryGetValue(key, out var field))
            {
                return Error.Validation(CampaignsErrorCodes.SegmentCustomFieldInvalid);
            }

            if (field.IsArchived && !allowArchived)
            {
                return Error.Validation(CampaignsErrorCodes.SegmentCustomFieldInvalid);
            }

            var operation = filter!.Operator?.Trim().ToLowerInvariant();
            if (!SegmentCustomFieldRules.IsOperatorSupported(field.FieldType, operation))
            {
                return Error.Validation(CampaignsErrorCodes.SegmentCustomFieldOperatorInvalid);
            }

            if (SegmentCustomFieldOperators.RequiresValue(operation)
                && !SegmentCustomFieldRules.IsValidValue(field.FieldType, field.Options, filter.Value?.Trim()))
            {
                return Error.Validation(CampaignsErrorCodes.SegmentCustomFieldValueInvalid);
            }
        }

        return null;
    }
}
