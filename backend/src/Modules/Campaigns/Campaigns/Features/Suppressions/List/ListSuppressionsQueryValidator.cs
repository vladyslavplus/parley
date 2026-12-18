using FluentValidation;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Paging;

namespace Parley.Campaigns.Features.Suppressions.List;

public sealed class ListSuppressionsQueryValidator : AbstractValidator<ListSuppressionsQuery>
{
    public ListSuppressionsQueryValidator()
    {
        RuleFor(query => query.After)
            .Must(value => value is null || KeysetCursor.TryDecode(value, out _)).WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(query => query.Q)
            .MaximumLength(CampaignsLimits.EmailMaximumLength).WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(query => query.Reason)
            .Must(value => string.IsNullOrEmpty(value) || SuppressionReasons.IsKnown(value))
            .WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(query => query.Sort)
            .Must(SuppressionListSortFields.IsValid).WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(query => query.Order)
            .Must(SortDirections.IsValid).WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
