using AwesomeAssertions;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Segments;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Campaigns.Shared;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Rfm;
using Parley.Insights.Contracts.Scores;
using Parley.SharedKernel.Errors;
using Xunit;

namespace Parley.UnitTests.Campaigns.Segments;

/// <summary>
/// A segment definition tree rejects wrong shapes, unknown segments, unsupported custom field operators, empty groups
/// and over-deep or oversized trees with stable validation codes.
/// </summary>
public sealed class SegmentDefinitionValidatorTests
{
    private const string GermanyCode = "DE";

    private readonly SegmentDefinitionValidator _validator = new();

    [Fact]
    public void Validate_RejectsNullCountryCode()
    {
        var definition = new SegmentDefinition { CountryCodes = ["US", null!] };

        _validator.Validate(definition).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_RejectsNullList_InsteadOfThrowing()
    {
        var definition = new SegmentDefinition { CountryCodes = null! };

        var result = _validator.Validate(definition);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error => error.PropertyName == nameof(SegmentDefinition.CountryCodes));
    }

    [Fact]
    public void Validate_RejectsEmptyOwnerIdentifier()
    {
        var definition = new SegmentDefinition { OwnerUserIds = [Guid.Empty] };

        _validator.Validate(definition).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_AcceptsWellFormedDefinition()
    {
        var definition = new SegmentDefinition { CountryCodes = [GermanyCode] };

        _validator.Validate(definition).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsKnownClvSegments()
    {
        var definition = new SegmentDefinition { ClvSegments = [ClvSegmentNames.HighValueActive, ClvSegmentNames.HighValueAtRisk] };

        _validator.Validate(definition).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsUnknownClvSegment()
    {
        var definition = new SegmentDefinition { ClvSegments = ["champions"] };

        var result = _validator.Validate(definition);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error => error.PropertyName == nameof(SegmentDefinition.ClvSegments));
    }

    [Fact]
    public void Validate_RejectsNullClvSegmentList()
    {
        var definition = new SegmentDefinition { ClvSegments = null! };

        _validator.Validate(definition).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_RejectsUnknownMatchModeAndAcceptsAny()
    {
        _validator.Validate(new SegmentDefinition { Match = SegmentMatchModes.Any }).IsValid.Should().BeTrue();

        var invalid = _validator.Validate(new SegmentDefinition { Match = "sometimes" });

        invalid.IsValid.Should().BeFalse();
        invalid.Errors.Should().ContainSingle(error =>
            error.PropertyName == nameof(SegmentDefinition.Match) && error.ErrorCode == ErrorCodes.ValidationFailed);
    }

    [Fact]
    public void Validate_RejectsUnknownRfmAndUpliftSegments()
    {
        var rfm = _validator.Validate(new SegmentDefinition { RfmSegments = ["not_a_segment"] });
        var uplift = _validator.Validate(new SegmentDefinition { UpliftSegments = ["champions"] });

        rfm.IsValid.Should().BeFalse();
        rfm.Errors.Should().ContainSingle(error => error.PropertyName == nameof(SegmentDefinition.RfmSegments));
        uplift.IsValid.Should().BeFalse();
        uplift.Errors.Should().ContainSingle(error => error.PropertyName == nameof(SegmentDefinition.UpliftSegments));
        _validator.Validate(new SegmentDefinition
        {
            RfmSegments = [RfmSegmentNames.Champions],
            UpliftSegments = [UpliftSegmentNames.Persuadable],
            DealStageIds = [Guid.NewGuid()],
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsEmptyStageIdentifier()
    {
        var result = _validator.Validate(new SegmentDefinition { DealStageIds = [Guid.Empty] });

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error => error.PropertyName == nameof(SegmentDefinition.DealStageIds));
    }

    [Fact]
    public void Validate_CustomFields_ChecksKeyShapeOperatorAndValue()
    {
        var invalidKey = _validator.Validate(new SegmentDefinition
        {
            CustomFields = [new SegmentCustomFieldFilter("Bad-Key", SegmentCustomFieldOperators.Eq, "x")],
        });
        var unknownOperator = _validator.Validate(new SegmentDefinition
        {
            CustomFields = [new SegmentCustomFieldFilter("note", "between", "x")],
        });
        var missingValue = _validator.Validate(new SegmentDefinition
        {
            CustomFields = [new SegmentCustomFieldFilter("note", SegmentCustomFieldOperators.Eq, null)],
        });
        var tooLong = _validator.Validate(new SegmentDefinition
        {
            CustomFields = [new SegmentCustomFieldFilter("note", SegmentCustomFieldOperators.Eq, new string('x', CampaignsLimits.SegmentCustomFieldValueMaximumLength + 1))],
        });
        var valid = _validator.Validate(new SegmentDefinition
        {
            CustomFields =
            [
                new SegmentCustomFieldFilter("note", SegmentCustomFieldOperators.Contains, "vip"),
                new SegmentCustomFieldFilter("score", SegmentCustomFieldOperators.Gte, "10"),
                new SegmentCustomFieldFilter("flag", SegmentCustomFieldOperators.IsSet),
            ],
        });

        invalidKey.Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentCustomFieldInvalid);
        unknownOperator.Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentCustomFieldOperatorInvalid);
        missingValue.Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentCustomFieldValueInvalid);
        tooLong.Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentCustomFieldValueInvalid);
        valid.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsEmptyNestedGroup()
    {
        var definition = new SegmentDefinition
        {
            Groups =
            [
                new SegmentDefinition { Match = SegmentMatchModes.Any, CountryCodes = [GermanyCode] },
                new SegmentDefinition(),
            ],
        };

        var result = _validator.Validate(definition);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.ErrorCode == CampaignsErrorCodes.SegmentGroupEmpty && error.PropertyName == "Groups[1]");
    }

    [Fact]
    public void Validate_RejectsTooManyGroupsPerLevelAndTooManyNodesAndTooDeepTree()
    {
        var tooManyAtLevel = new SegmentDefinition
        {
            Groups = Enumerable.Range(0, CampaignsLimits.SegmentMaxGroupsPerLevel + 1)
                .Select(_ => new SegmentDefinition { CountryCodes = [GermanyCode] })
                .ToList(),
        };

        var tooManyNodes = new SegmentDefinition
        {
            Groups = Enumerable.Range(0, 9)
                .Select(_ => new SegmentDefinition
                {
                    CountryCodes = [GermanyCode],
                    Groups =
                    [
                        new SegmentDefinition { CountryCodes = [GermanyCode] },
                        new SegmentDefinition { CountryCodes = [GermanyCode] },
                    ],
                })
                .ToList(),
        };

        var tooDeep = new SegmentDefinition { Groups = [NestedGroup(CampaignsLimits.SegmentMaxDepth + 1)] };

        _validator.Validate(tooManyAtLevel).Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentTreeTooDeep);
        _validator.Validate(tooManyNodes).Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentTreeTooDeep);
        _validator.Validate(tooDeep).Errors.Should().Contain(error => error.ErrorCode == CampaignsErrorCodes.SegmentTreeTooDeep);
    }

    [Fact]
    public void Validate_AcceptsTreeAtDepthAndNodeLimits()
    {
        var atDepth = new SegmentDefinition { Groups = [NestedGroup(CampaignsLimits.SegmentMaxDepth)] };

        _validator.Validate(atDepth).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_ValidatesCriteriaInsideNestedGroups()
    {
        var definition = new SegmentDefinition
        {
            Groups =
            [
                new SegmentDefinition
                {
                    CountryCodes = [GermanyCode],
                    UpliftSegments = ["not_a_segment"],
                },
            ],
        };

        var result = _validator.Validate(definition);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.PropertyName == "Groups[0].UpliftSegments" && error.ErrorCode == ErrorCodes.ValidationFailed);
    }

    private static SegmentDefinition NestedGroup(int depth)
    {
        var group = new SegmentDefinition { CountryCodes = [GermanyCode] };
        for (var level = 1; level < depth; level++)
        {
            group = new SegmentDefinition { CountryCodes = [GermanyCode], Groups = [group] };
        }

        return group;
    }
}
