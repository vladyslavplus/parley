using FluentValidation;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Campaigns.Features.Segments.Members;

public sealed class RemoveSegmentMembersCommandValidator : AbstractValidator<RemoveSegmentMembersCommand>
{
    public RemoveSegmentMembersCommandValidator()
    {
        RuleFor(command => command.SegmentId)
            .NotEqual(Guid.Empty).WithErrorCode(ErrorCodes.ValidationFailed);
        RuleFor(command => command.ContactIds)
            .NotEmpty().WithErrorCode(ErrorCodes.ValidationFailed)
            .Must(ids => ids.Count <= CampaignsLimits.SegmentMembersBulkMaximumCount).WithErrorCode(ErrorCodes.ValidationFailed)
            .Must(ids => ids.All(id => id != Guid.Empty)).WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
