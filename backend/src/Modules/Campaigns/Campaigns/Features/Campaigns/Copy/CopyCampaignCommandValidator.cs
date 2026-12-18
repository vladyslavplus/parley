using FluentValidation;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Errors;

namespace Parley.Campaigns.Features.Campaigns.Copy;

public sealed class CopyCampaignCommandValidator : AbstractValidator<CopyCampaignCommand>
{
    public CopyCampaignCommandValidator()
    {
        RuleFor(command => command.Name)
            .Must(name => name is null || name.Trim().Length <= CampaignsLimits.NameMaximumLength)
            .WithErrorCode(ErrorCodes.ValidationFailed);
    }
}
