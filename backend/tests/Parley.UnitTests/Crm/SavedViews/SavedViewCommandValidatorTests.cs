using AwesomeAssertions;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Create;
using Parley.Crm.Features.SavedViews.Update;
using Xunit;

namespace Parley.UnitTests.Crm.SavedViews;

public sealed class SavedViewCommandValidatorTests
{
    private static readonly CreateSavedViewCommandValidator CreateValidator = new();
    private static readonly UpdateSavedViewCommandValidator UpdateValidator = new();

    [Fact]
    public void Create_WithValidTableNameAndState_Passes()
    {
        var command = new CreateSavedViewCommand(
            SavedViewTableKeys.Contacts,
            "VIP contacts",
            false,
            new SavedTableViewState
            {
                Filters = new Dictionary<string, string>(StringComparer.Ordinal) { ["tagId"] = "tag-1" },
            });

        CreateValidator.Validate(command).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void Create_WithInvalidTableKey_Fails(string tableKey)
    {
        var command = new CreateSavedViewCommand(tableKey, "VIP contacts", false, new SavedTableViewState());

        CreateValidator.Validate(command).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Create_WithInvalidFilterKeyForTable_Fails()
    {
        var command = new CreateSavedViewCommand(
            SavedViewTableKeys.Contacts,
            "VIP contacts",
            false,
            new SavedTableViewState
            {
                Filters = new Dictionary<string, string>(StringComparer.Ordinal) { ["status"] = "open" },
            });

        CreateValidator.Validate(command).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Create_WithInvalidStateShape_Fails()
    {
        var invalidOrder = new CreateSavedViewCommand(
            SavedViewTableKeys.Tasks,
            "Tasks",
            false,
            new SavedTableViewState { Order = "sideways" });
        var missingState = new CreateSavedViewCommand(SavedViewTableKeys.Orders, "Orders", false, null);

        CreateValidator.Validate(invalidOrder).IsValid.Should().BeFalse();
        CreateValidator.Validate(missingState).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Create_WithBlankOrTooLongName_Fails()
    {
        CreateValidator.Validate(new CreateSavedViewCommand(SavedViewTableKeys.Contacts, "   ", false, new SavedTableViewState()))
            .IsValid.Should().BeFalse();
        CreateValidator.Validate(
                new CreateSavedViewCommand(
                    SavedViewTableKeys.Contacts,
                    new string('x', 101),
                    false,
                    new SavedTableViewState()))
            .IsValid.Should().BeFalse();
    }

    [Fact]
    public void Update_ValidatesNameStatePresenceAndVersion()
    {
        var valid = new UpdateSavedViewCommand(Guid.CreateVersion7(), "Renamed", false, new SavedTableViewState(), 2u);
        var missingState = new UpdateSavedViewCommand(Guid.CreateVersion7(), "Renamed", false, null, 2u);
        var zeroVersion = new UpdateSavedViewCommand(Guid.CreateVersion7(), "Renamed", false, new SavedTableViewState(), 0u);
        var blankName = new UpdateSavedViewCommand(Guid.CreateVersion7(), " ", false, new SavedTableViewState(), 2u);

        UpdateValidator.Validate(valid).IsValid.Should().BeTrue();
        UpdateValidator.Validate(missingState).IsValid.Should().BeFalse();
        UpdateValidator.Validate(zeroVersion).IsValid.Should().BeFalse();
        UpdateValidator.Validate(blankName).IsValid.Should().BeFalse();
    }
}
