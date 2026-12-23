using FluentValidation;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Crm.Features.SavedViews.Update;

public sealed class UpdateSavedViewCommandValidator : AbstractValidator<UpdateSavedViewCommand>
{
    public UpdateSavedViewCommandValidator()
    {
        RuleFor(command => command.Name)
            .Must(SavedViewRules.IsValidName)
            .WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(command => command.State)
            .NotNull().WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(command => command.Version)
            .GreaterThan(0u).WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
