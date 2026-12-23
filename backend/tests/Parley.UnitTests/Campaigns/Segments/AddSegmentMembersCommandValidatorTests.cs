using AwesomeAssertions;
using Parley.Campaigns.Features.Segments.Members;
using Parley.Campaigns.Shared;
using Xunit;

namespace Parley.UnitTests.Campaigns.Segments;

public sealed class AddSegmentMembersCommandValidatorTests
{
    private static readonly AddSegmentMembersCommandValidator AddValidator = new();
    private static readonly RemoveSegmentMembersCommandValidator RemoveValidator = new();

    [Fact]
    public void ValidCommand_Passes()
    {
        var command = new AddSegmentMembersCommand(Guid.CreateVersion7(), [Guid.CreateVersion7()]);

        AddValidator.Validate(command).IsValid.Should().BeTrue();
    }

    [Fact]
    public void EmptySegmentOrContactList_IsRejected()
    {
        var emptySegment = new AddSegmentMembersCommand(Guid.Empty, [Guid.CreateVersion7()]);
        var emptyContacts = new AddSegmentMembersCommand(Guid.CreateVersion7(), []);

        AddValidator.Validate(emptySegment).IsValid.Should().BeFalse();
        AddValidator.Validate(emptyContacts).IsValid.Should().BeFalse();
        RemoveValidator.Validate(new RemoveSegmentMembersCommand(Guid.CreateVersion7(), [])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TooManyContacts_AreRejected()
    {
        var contacts = Enumerable.Range(0, CampaignsLimits.SegmentMembersBulkMaximumCount + 1)
            .Select(_ => Guid.CreateVersion7())
            .ToList();

        AddValidator.Validate(new AddSegmentMembersCommand(Guid.CreateVersion7(), contacts)).IsValid.Should().BeFalse();
        RemoveValidator.Validate(new RemoveSegmentMembersCommand(Guid.CreateVersion7(), contacts)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void EmptyContactIdentifier_IsRejected()
    {
        AddValidator.Validate(new AddSegmentMembersCommand(Guid.CreateVersion7(), [Guid.Empty])).IsValid.Should().BeFalse();
        RemoveValidator.Validate(new RemoveSegmentMembersCommand(Guid.CreateVersion7(), [Guid.Empty])).IsValid.Should().BeFalse();
    }
}
