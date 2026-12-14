using FluentValidation;
using Parley.Crm.Features.Orders.Shared;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Paging;

namespace Parley.Crm.Features.Orders.List;

public sealed class ListOrdersQueryValidator : AbstractValidator<ListOrdersQuery>
{
    public ListOrdersQueryValidator()
    {
        RuleFor(query => query.After)
            .Must(value => value is null || KeysetCursor.TryDecode(value, out _)).WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(query => query.Sort)
            .Must(OrderSortFields.IsValid).WithErrorCode(ErrorCodes.ValidationFailed);

        RuleFor(query => query.Order)
            .Must(SortDirections.IsValid).WithErrorCode(ErrorCodes.ValidationFailed);

        OrderFilterRules.ApplyTo(this, query => query.Filter);
    }
}
