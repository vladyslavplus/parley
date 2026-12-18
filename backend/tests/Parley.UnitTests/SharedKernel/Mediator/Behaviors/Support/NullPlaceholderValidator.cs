using FluentValidation;
using FluentValidation.Results;
using Parley.SharedKernel.Errors;

namespace Parley.UnitTests.SharedKernel.Mediator.Behaviors.Support;

public sealed class NullPlaceholderValidator : AbstractValidator<SampleQuery>
{
    public NullPlaceholderValidator()
    {
        RuleFor(query => query.Value)
            .Custom((_, context) => context.AddFailure(new ValidationFailure(nameof(SampleQuery.Value), "invalid")
            {
                ErrorCode = ErrorCodes.ValidationFailed,
                FormattedMessagePlaceholderValues = null!,
            }));
    }
}
