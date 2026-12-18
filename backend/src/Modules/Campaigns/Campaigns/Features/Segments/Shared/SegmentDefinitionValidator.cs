using FluentValidation;
using FluentValidation.Results;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Segments;
using Parley.Campaigns.Shared;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Rfm;
using Parley.Insights.Contracts.Scores;
using Parley.SharedKernel.Errors;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>
/// Input limits of a segment definition tree. Every list is bounded, every value has the shape its filter needs, groups
/// nest up to <see cref="CampaignsLimits.SegmentMaxDepth"/> levels, and a child group must contain a criterion.
/// </summary>
public sealed class SegmentDefinitionValidator : AbstractValidator<SegmentDefinition>
{
    public SegmentDefinitionValidator()
    {
        RuleFor(definition => definition)
            .Custom((definition, context) =>
            {
                var nodeCount = 1;
                ValidateNode(definition, string.Empty, context, depth: 0, ref nodeCount);
            });
    }

    private static void ValidateNode(
        SegmentDefinition node,
        string prefix,
        ValidationContext<SegmentDefinition> context,
        int depth,
        ref int nodeCount)
    {
        if (!SegmentMatchModes.IsKnown(node.Match))
        {
            AddFailure(context, prefix + nameof(SegmentDefinition.Match), ErrorCodes.ValidationFailed);
        }

        ValidateIdentifiers(node.OwnerUserIds, prefix + nameof(SegmentDefinition.OwnerUserIds), context);
        ValidateIdentifiers(node.TagIds, prefix + nameof(SegmentDefinition.TagIds), context);
        ValidateCountryCodes(node.CountryCodes, prefix + nameof(SegmentDefinition.CountryCodes), context);
        ValidateSegments(node.RfmSegments, RfmSegmentNames.All, prefix + nameof(SegmentDefinition.RfmSegments), context);
        ValidateSegments(node.ClvSegments, ClvSegmentNames.All, prefix + nameof(SegmentDefinition.ClvSegments), context);
        ValidateSegments(node.UpliftSegments, UpliftSegmentNames.All, prefix + nameof(SegmentDefinition.UpliftSegments), context);
        if (node.DaysSinceLastOrder is { } days && days is < 0 or > CampaignsLimits.SegmentDaysSinceLastOrderMaximum)
        {
            AddFailure(context, prefix + nameof(SegmentDefinition.DaysSinceLastOrder), ErrorCodes.ValidationFailed);
        }

        ValidateIdentifiers(node.DealStageIds, prefix + nameof(SegmentDefinition.DealStageIds), context);
        ValidateCustomFields(node.CustomFields, prefix, context);
        ValidateGroups(node.Groups, prefix, context, depth, ref nodeCount);
    }

    private static void ValidateIdentifiers(
        List<Guid>? identifiers,
        string propertyName,
        ValidationContext<SegmentDefinition> context)
    {
        if (identifiers is null)
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
            return;
        }

        if (identifiers.Count > CampaignsLimits.SegmentListMaximumCount || identifiers.Any(id => id == Guid.Empty))
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
        }
    }

    private static void ValidateCountryCodes(
        List<string>? codes,
        string propertyName,
        ValidationContext<SegmentDefinition> context)
    {
        if (codes is null)
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
            return;
        }

        if (codes.Count > CampaignsLimits.SegmentListMaximumCount || !codes.All(IsCountryCode))
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
        }
    }

    private static void ValidateSegments(
        List<string>? segments,
        IReadOnlyList<string> known,
        string propertyName,
        ValidationContext<SegmentDefinition> context)
    {
        if (segments is null)
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
            return;
        }

        if (segments.Count > CampaignsLimits.SegmentListMaximumCount
            || segments.Any(segment => segment is null || !known.Contains(segment, StringComparer.Ordinal)))
        {
            AddFailure(context, propertyName, ErrorCodes.ValidationFailed);
        }
    }

    private static void ValidateCustomFields(
        List<SegmentCustomFieldFilter>? filters,
        string prefix,
        ValidationContext<SegmentDefinition> context)
    {
        var property = prefix + nameof(SegmentDefinition.CustomFields);
        if (filters is null)
        {
            AddFailure(context, property, ErrorCodes.ValidationFailed);
            return;
        }

        if (filters.Count > CampaignsLimits.SegmentCustomFieldMaximumCount)
        {
            AddFailure(context, property, CampaignsErrorCodes.SegmentCustomFieldInvalid);
        }

        for (var index = 0; index < filters.Count; index++)
        {
            var filter = filters[index];
            var filterPath = $"{property}[{index}]";
            if (filter is null)
            {
                AddFailure(context, filterPath, CampaignsErrorCodes.SegmentCustomFieldInvalid);
                continue;
            }

            var key = filter.Key?.Trim().ToLowerInvariant();
            if (!SegmentCustomFieldRules.IsValidKey(key))
            {
                AddFailure(context, filterPath + "." + nameof(SegmentCustomFieldFilter.Key), CampaignsErrorCodes.SegmentCustomFieldInvalid);
            }

            var operation = filter.Operator?.Trim().ToLowerInvariant();
            if (operation is null || !SegmentCustomFieldOperators.All.Contains(operation))
            {
                AddFailure(context, filterPath + "." + nameof(SegmentCustomFieldFilter.Operator), CampaignsErrorCodes.SegmentCustomFieldOperatorInvalid);
                continue;
            }

            if (!SegmentCustomFieldOperators.RequiresValue(operation))
            {
                continue;
            }

            var value = filter.Value?.Trim();
            if (string.IsNullOrWhiteSpace(value) || value.Length > CampaignsLimits.SegmentCustomFieldValueMaximumLength)
            {
                AddFailure(context, filterPath + "." + nameof(SegmentCustomFieldFilter.Value), CampaignsErrorCodes.SegmentCustomFieldValueInvalid);
            }
        }
    }

    private static void ValidateGroups(
        List<SegmentDefinition>? groups,
        string prefix,
        ValidationContext<SegmentDefinition> context,
        int depth,
        ref int nodeCount)
    {
        var property = prefix + nameof(SegmentDefinition.Groups);
        if (groups is null)
        {
            AddFailure(context, property, ErrorCodes.ValidationFailed);
            return;
        }

        if (groups.Count > CampaignsLimits.SegmentMaxGroupsPerLevel)
        {
            AddFailure(context, property, CampaignsErrorCodes.SegmentTreeTooDeep);
        }

        if (depth + 1 > CampaignsLimits.SegmentMaxDepth)
        {
            if (groups.Count > 0)
            {
                AddFailure(context, property, CampaignsErrorCodes.SegmentTreeTooDeep);
            }

            return;
        }

        for (var index = 0; index < groups.Count; index++)
        {
            nodeCount++;
            if (nodeCount > CampaignsLimits.SegmentMaxTotalNodes)
            {
                AddFailure(context, property, CampaignsErrorCodes.SegmentTreeTooDeep);
                return;
            }

            var group = groups[index];
            if (group is null || !SegmentAudienceRules.HasAnyCriterion(group))
            {
                AddFailure(context, $"{property}[{index}]", CampaignsErrorCodes.SegmentGroupEmpty);
                continue;
            }

            ValidateNode(group, $"{property}[{index}].", context, depth + 1, ref nodeCount);
        }
    }

    private static bool IsCountryCode(string? code) =>
        code is not null && code.Length == CampaignsLimits.SegmentCountryCodeLength && code.All(char.IsAsciiLetter);

    private static void AddFailure(ValidationContext<SegmentDefinition> context, string propertyName, string errorCode) =>
        context.AddFailure(new ValidationFailure(context.PropertyChain.BuildPropertyPath(propertyName), errorCode)
        {
            ErrorCode = errorCode,
            FormattedMessagePlaceholderValues = new Dictionary<string, object>(),
        });
}
