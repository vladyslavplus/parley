using System.Linq.Expressions;
using FluentValidation;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Crm.Features.Orders.Shared;

/// <summary>Validation of the order filters, shared by the order list and the order summary.</summary>
public static class OrderFilterRules
{
    /// <summary>Applies the filter rules to the filter of a query.</summary>
    public static void ApplyTo<TCommand>(AbstractValidator<TCommand> validator, Expression<Func<TCommand, OrderFilter>> filter)
    {
        validator.RuleFor(filter)
            .Must(value => value.Search is null || value.Search.Length <= CrmLimits.OrderSearchMaximumLength)
            .WithName(nameof(OrderFilter.Search))
            .WithErrorCode(ErrorCodes.ValidationFailed);

        validator.RuleFor(filter)
            .Must(value => value.Source is null || OrderSources.All.Contains(value.Source))
            .WithName(nameof(OrderFilter.Source))
            .WithErrorCode(ErrorCodes.ValidationFailed);

        validator.RuleFor(filter)
            .Must(value => OrderCancellationFilters.IsValid(value.Cancellations))
            .WithName(nameof(OrderFilter.Cancellations))
            .WithErrorCode(ErrorCodes.ValidationFailed);

        validator.RuleFor(filter)
            .Must(value => value.OrderedFrom is null || value.OrderedTo is null || value.OrderedFrom <= value.OrderedTo)
            .WithName(nameof(OrderFilter.OrderedTo))
            .WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
