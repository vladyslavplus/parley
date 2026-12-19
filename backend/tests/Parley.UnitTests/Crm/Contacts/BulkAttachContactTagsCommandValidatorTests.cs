using AwesomeAssertions;
using Parley.Crm.Features.Contacts.BulkTags;
using Parley.Crm.Shared;
using Xunit;

namespace Parley.UnitTests.Crm.Contacts;

public sealed class BulkAttachContactTagsCommandValidatorTests
{
    private static readonly BulkAttachContactTagsCommandValidator AttachValidator = new();
    private static readonly BulkDetachContactTagsCommandValidator DetachValidator = new();

    [Fact]
    public void ValidCommand_Passes()
    {
        var command = new BulkAttachContactTagsCommand([Guid.CreateVersion7()], [Guid.CreateVersion7()]);

        AttachValidator.Validate(command).IsValid.Should().BeTrue();
    }

    [Fact]
    public void EmptyContactOrTagLists_AreRejected()
    {
        var noContacts = new BulkAttachContactTagsCommand([], [Guid.CreateVersion7()]);
        var noTags = new BulkAttachContactTagsCommand([Guid.CreateVersion7()], []);

        AttachValidator.Validate(noContacts).IsValid.Should().BeFalse();
        AttachValidator.Validate(noTags).IsValid.Should().BeFalse();
        DetachValidator.Validate(new BulkDetachContactTagsCommand([], [])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TooManyContactsOrTags_AreRejected()
    {
        var contacts = Enumerable.Range(0, CrmLimits.BulkMaximumCount + 1).Select(_ => Guid.CreateVersion7()).ToList();
        var tags = Enumerable.Range(0, CrmLimits.BulkTagsMaximumCount + 1).Select(_ => Guid.CreateVersion7()).ToList();

        AttachValidator.Validate(new BulkAttachContactTagsCommand(contacts, [Guid.CreateVersion7()])).IsValid.Should().BeFalse();
        AttachValidator.Validate(new BulkAttachContactTagsCommand([Guid.CreateVersion7()], tags)).IsValid.Should().BeFalse();
        DetachValidator.Validate(new BulkDetachContactTagsCommand(contacts, [Guid.CreateVersion7()])).IsValid.Should().BeFalse();
        DetachValidator.Validate(new BulkDetachContactTagsCommand([Guid.CreateVersion7()], tags)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void EmptyIdentifiers_AreRejected()
    {
        var withEmptyContact = new BulkAttachContactTagsCommand([Guid.Empty], [Guid.CreateVersion7()]);
        var withEmptyTag = new BulkAttachContactTagsCommand([Guid.CreateVersion7()], [Guid.Empty]);

        AttachValidator.Validate(withEmptyContact).IsValid.Should().BeFalse();
        AttachValidator.Validate(withEmptyTag).IsValid.Should().BeFalse();
        DetachValidator.Validate(new BulkDetachContactTagsCommand([Guid.Empty], [Guid.CreateVersion7()])).IsValid.Should().BeFalse();
        DetachValidator.Validate(new BulkDetachContactTagsCommand([Guid.CreateVersion7()], [Guid.Empty])).IsValid.Should().BeFalse();
    }
}
