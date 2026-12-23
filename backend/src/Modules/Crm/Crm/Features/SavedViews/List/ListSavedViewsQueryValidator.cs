using FluentValidation;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Crm.Features.SavedViews.List;

public sealed class ListSavedViewsQueryValidator : AbstractValidator<ListSavedViewsQuery>
{
    public ListSavedViewsQueryValidator()
    {
        RuleFor(query => query.TableKey)
            .Must(tableKey => SavedViewTableKeys.IsKnown(SavedViewRules.NormalizeTableKey(tableKey)))
            .WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
