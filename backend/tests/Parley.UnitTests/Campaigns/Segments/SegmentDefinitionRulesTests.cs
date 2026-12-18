using AwesomeAssertions;
using Parley.Campaigns.Domain.Segments;
using Parley.Campaigns.Features.Segments.Shared;
using Xunit;

namespace Parley.UnitTests.Campaigns.Segments;

/// <summary>Definition normalization and the recursive tree inspection helpers used by the handlers and the compiler.</summary>
public sealed class SegmentDefinitionRulesTests
{
    private static readonly Guid FirstId = Guid.Parse("0192f5a1-0000-7000-8000-000000000021");
    private static readonly Guid SecondId = Guid.Parse("0192f5a1-0000-7000-8000-000000000022");
    private static readonly Guid ThirdId = Guid.Parse("0192f5a1-0000-7000-8000-000000000023");

    [Fact]
    public void Normalize_TrimsSortsDeduplicatesAndNormalizesNestedGroups()
    {
        var definition = new SegmentDefinition
        {
            Match = " ANY ",
            OwnerUserIds = [SecondId, FirstId, SecondId],
            CountryCodes = [" fr ", "de", "FR"],
            TagIds = [ThirdId, SecondId, ThirdId],
            RfmSegments = ["regular", "champions", " champions "],
            ClvSegments = ["low_value_active", "high_value_active"],
            UpliftSegments = ["sure_thing", "persuadable"],
            DealStageIds = [ThirdId, FirstId],
            CustomFields =
            [
                new SegmentCustomFieldFilter(" Note ", " EQ ", " vip "),
                new SegmentCustomFieldFilter(" Score ", " IS_SET ", "ignored"),
            ],
            Groups =
            [
                new SegmentDefinition
                {
                    Match = "Any",
                    CountryCodes = ["gb"],
                    CustomFields = [new SegmentCustomFieldFilter("Flag", "Neq", " true ")],
                },
            ],
        };

        var normalized = SegmentDefinitionRules.Normalize(definition);

        normalized.Match.Should().Be(SegmentMatchModes.Any);
        normalized.OwnerUserIds.Should().Equal(FirstId, SecondId);
        normalized.CountryCodes.Should().Equal("DE", "FR");
        normalized.TagIds.Should().Equal(SecondId, ThirdId);
        normalized.RfmSegments.Should().Equal("champions", "regular");
        normalized.ClvSegments.Should().Equal("high_value_active", "low_value_active");
        normalized.UpliftSegments.Should().Equal("persuadable", "sure_thing");
        normalized.DealStageIds.Should().Equal(FirstId, ThirdId);
        normalized.CustomFields.Should().Equal(
            new SegmentCustomFieldFilter("note", "eq", "vip"),
            new SegmentCustomFieldFilter("score", "is_set", null));
        normalized.Groups.Should().ContainSingle();
        normalized.Groups[0].Match.Should().Be(SegmentMatchModes.Any);
        normalized.Groups[0].CountryCodes.Should().Equal("GB");
        normalized.Groups[0].CustomFields.Should().Equal(new SegmentCustomFieldFilter("flag", "neq", "true"));
    }

    [Fact]
    public void Normalize_DefaultMatchIsAll()
    {
        var normalized = SegmentDefinitionRules.Normalize(new SegmentDefinition { Match = null! });

        normalized.Match.Should().Be(SegmentMatchModes.All);
    }

    [Fact]
    public void TreeInspectionHelpers_AreRecursive()
    {
        var definition = new SegmentDefinition
        {
            CountryCodes = ["DE"],
            Groups =
            [
                new SegmentDefinition
                {
                    RfmSegments = ["champions"],
                    CustomFields = [new SegmentCustomFieldFilter("note", "eq", "vip")],
                    Groups =
                    [
                        new SegmentDefinition
                        {
                            ClvSegments = ["high_value_active"],
                            UpliftSegments = ["persuadable"],
                            DealStageIds = [FirstId],
                            CustomFields = [new SegmentCustomFieldFilter("score", "gte", "10")],
                        },
                    ],
                },
            ],
        };
        var empty = new SegmentDefinition();

        SegmentAudienceRules.HasAnyCriterion(definition).Should().BeTrue();
        SegmentAudienceRules.HasAnyCriterion(empty).Should().BeFalse();
        SegmentAudienceRules.NeedsRfm(definition).Should().BeTrue();
        SegmentAudienceRules.NeedsClv(definition).Should().BeTrue();
        SegmentAudienceRules.NeedsUplift(definition).Should().BeTrue();
        SegmentAudienceRules.NeedsRfm(empty).Should().BeFalse();
        SegmentAudienceRules.NeedsClv(empty).Should().BeFalse();
        SegmentAudienceRules.NeedsUplift(empty).Should().BeFalse();
        SegmentAudienceRules.CollectCustomFieldFilters(definition).Should().HaveCount(2);
    }
}
