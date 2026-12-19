using FluentValidation;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Crm.Features.SavedViews.Create;

public sealed class CreateSavedViewCommandValidator : AbstractValidator<CreateSavedViewCommand>
{
    public CreateSavedViewCommandValidator()
    {
        RuleFor(command => command.TableKey)
            .Must(tableKey => SavedViewTableKeys.IsKnown(SavedViewRules.NormalizeTableKey(tableKey)))
            .WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(command => command.Name)
            .Must(SavedViewRules.IsValidName)
            .WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(command => command).Custom((command, context) =>
        {
            var tableKey = SavedViewRules.NormalizeTableKey(command.TableKey);
            if (!SavedViewTableKeys.IsKnown(tableKey))
            {
                return;
            }

            if (!SavedViewRules.TryNormalizeState(command.State, tableKey!, out _, out var invalidField))
            {
                context.AddFailure(
                    invalidField is null ? nameof(CreateSavedViewCommand.State) : $"{nameof(CreateSavedViewCommand.State)}.{invalidField}",
                    ErrorCodes.ValidationFailed);
            }
        });
    }
}
