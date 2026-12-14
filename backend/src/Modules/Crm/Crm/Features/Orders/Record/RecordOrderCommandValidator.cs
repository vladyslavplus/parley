using FluentValidation;
using Microsoft.Extensions.Options;
using Parley.Crm.Options;
using Parley.Crm.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Crm.Features.Orders.Record;

public sealed class RecordOrderCommandValidator : AbstractValidator<RecordOrderCommand>
{
    public RecordOrderCommandValidator(TimeProvider timeProvider, IOptions<CrmOrderOptions> options)
    {
        RuleFor(command => command.ContactId)
            .Must(value => value is not null && value != Guid.Empty).WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(command => command.OrderedAt)
            .Must(value => value is not null
                && value.Value <= timeProvider.GetUtcNow().Add(options.Value.FutureTolerance))
            .WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(command => command.TotalAmount)
            .Must(value => value is > 0m and <= CrmLimits.OrderTotalMaximum)
            .WithErrorCode(ErrorCodes.ValidationFailed)
            .Must(value => value is null || decimal.Round(value.Value, CrmLimits.MoneyScale) == value.Value)
            .WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(command => command.LineCount)
            .Must(value => value is >= 1 and <= CrmLimits.OrderLineCountMaximum)
            .WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(command => command.ExternalRef)
            .MaximumLength(CrmLimits.ExternalRefMaximumLength).WithErrorCode(ErrorCodes.ValidationFailed)
            .Must(value => value is null || !string.IsNullOrWhiteSpace(value)).WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
