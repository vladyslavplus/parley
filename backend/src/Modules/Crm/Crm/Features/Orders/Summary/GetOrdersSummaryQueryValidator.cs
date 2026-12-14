using FluentValidation;
using Parley.Crm.Features.Orders.Shared;

namespace Parley.Crm.Features.Orders.Summary;

public sealed class GetOrdersSummaryQueryValidator : AbstractValidator<GetOrdersSummaryQuery>
{
    public GetOrdersSummaryQueryValidator()
    {
        OrderFilterRules.ApplyTo(this, query => query.Filter);
    }
}
