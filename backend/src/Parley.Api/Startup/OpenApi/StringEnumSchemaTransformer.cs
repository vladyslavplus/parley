using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Parley.Api.Controllers.Campaigns.Requests;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Crm.Contracts.Search;
using Parley.Crm.Domain.Exports;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Contacts.Exports.Shared;
using Parley.Crm.Features.Contacts.Shared;
using Parley.Crm.Features.CustomFields.Shared;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Shared.CustomFields;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Priority.Shared;
using Parley.Insights.Features.Scores.Read;
using Parley.Insights.Features.Scoring.Status;

namespace Parley.Api.Startup.OpenApi;

/// <summary>
/// Adds the allowed values to the string properties whose values come from constants (export status,
/// search kind, custom field type and entity type). The generated client then types them as unions
/// instead of plain strings. Each entry names a response type, its JSON property and the values.
/// </summary>
public sealed class StringEnumSchemaTransformer : IOpenApiSchemaTransformer
{
    private static readonly IReadOnlyDictionary<Type, IReadOnlyDictionary<string, IReadOnlyList<string>>> EnumProperties =
        new Dictionary<Type, IReadOnlyDictionary<string, IReadOnlyList<string>>>
        {
            [typeof(ContactExportView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Status] = ContactExportStatuses.All,
            },
            [typeof(CrmImportView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Status] = CrmImportStatuses.All,
                [JsonNames.Kind] = CrmImportKinds.All,
                [JsonNames.DuplicateMode] = CrmImportDuplicateModes.All,
            },
            [typeof(CrmImportPreviewView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Kind] = CrmImportKinds.All,
            },
            [typeof(CrmImportPreviewSampleRowView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Action] = CrmImportRowActions.All,
            },
            [typeof(SearchResultItem)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Kind] = SearchResultKinds.All,
            },
            [typeof(CustomFieldDefinitionView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.EntityType] = CustomFieldRules.EntityTypes,
                [JsonNames.FieldType] = CustomFieldRules.FieldTypes,
            },
            [typeof(ScoringKindStatusView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.Freshness] = ScoringFreshnessStatuses.All,
                [JsonNames.LastRunStatus] = ScoringRunStatuses.All,
            },
            [typeof(CampaignView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.TargetingMode] = CampaignTargetingModes.Known,
            },
            [typeof(CampaignSummaryView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.TargetingMode] = CampaignTargetingModes.Known,
            },
            [typeof(CampaignRequest)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.TargetingMode] = CampaignTargetingModes.Known,
            },
            [typeof(ContactView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.ClvSegment] = ClvSegmentNames.All,
            },
            [typeof(PriorityItemView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.ClvSegment] = ClvSegmentNames.All,
            },
            [typeof(ContactScoresView)] = new Dictionary<string, IReadOnlyList<string>>
            {
                [JsonNames.ClvSegment] = ClvSegmentNames.All,
            },
        };

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (!EnumProperties.TryGetValue(context.JsonTypeInfo.Type, out var properties))
        {
            return Task.CompletedTask;
        }

        foreach (var (name, values) in properties)
        {
            if (schema.Properties is not null
                && schema.Properties.TryGetValue(name, out var property)
                && property is OpenApiSchema stringSchema)
            {
                var isNullable = stringSchema.Type?.HasFlag(JsonSchemaType.Null) == true;
                stringSchema.Type = isNullable
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String;
                var allowed = values.Select(JsonNode (value) => JsonValue.Create(value)!).ToList();
                if (isNullable)
                {
                    allowed.Add(null!);
                }

                stringSchema.Enum = allowed;
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>JSON property names as the API serializes them (camel case).</summary>
    private static class JsonNames
    {
        public const string Status = "status";

        public const string Kind = "kind";

        public const string EntityType = "entityType";

        public const string FieldType = "fieldType";

        public const string DuplicateMode = "duplicateMode";

        public const string Action = "action";

        public const string Freshness = "freshness";

        public const string LastRunStatus = "lastRunStatus";

        public const string TargetingMode = "targetingMode";

        public const string ClvSegment = "clvSegment";
    }
}
