using AwesomeAssertions;
using Parley.Insights.Options;
using Xunit;

namespace Parley.UnitTests.Insights.Scoring;

public sealed class InsightsClvRefitOptionRulesTests
{
    [Fact]
    public void ClvRefitIsValid_AcceptsTheDefaults()
    {
        InsightsOptionRules.ClvRefitIsValid(new InsightsClvRefitOptions()).Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ClvRefitIsValid_RefusesANonPositiveCustomerMinimum(int minimum)
    {
        var options = Valid();
        options.MinimumCustomers = minimum;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Fact]
    public void ClvRefitIsValid_RefusesARepeatMinimumAboveTheCustomerMinimum()
    {
        var options = Valid();
        options.MinimumCustomers = 10;
        options.MinimumRepeatCustomers = 11;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Fact]
    public void ClvRefitIsValid_RefusesAMaximumBelowTheCustomerMinimum()
    {
        var options = Valid();
        options.MinimumCustomers = 100;
        options.MaximumCustomers = 99;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Theory]
    [InlineData(9)]
    [InlineData(201)]
    public void ClvRefitIsValid_RefusesBootstrapReplicatesOutsideTheContractRange(int replicates)
    {
        var options = Valid();
        options.BootstrapReplicates = replicates;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Theory]
    [InlineData(9)]
    [InlineData(601)]
    public void ClvRefitIsValid_RefusesATimeoutOutsideTheAllowedRange(int seconds)
    {
        var options = Valid();
        options.TimeoutSeconds = seconds;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Fact]
    public void ClvRefitIsValid_RefusesANonPositiveStaleWindow()
    {
        var options = Valid();
        options.RunStaleAfter = TimeSpan.Zero;

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    [Fact]
    public void ClvRefitIsValid_RefusesABlankQueueName()
    {
        var options = Valid();
        options.QueueName = " ";

        InsightsOptionRules.ClvRefitIsValid(options).Should().BeFalse();
    }

    private static InsightsClvRefitOptions Valid() => new();
}
