using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Copy;

public sealed class CopyCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IPermissionChecker permissions,
    IModuleOutbox<CampaignsDbContext> outbox,
    IStringLocalizerFactory localizerFactory,
    TimeProvider timeProvider) : IRequestHandler<CopyCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(CopyCampaignCommand command, CancellationToken cancellationToken)
    {
        var source = await dbContext.Campaigns
            .AsNoTracking()
            .FirstOrDefaultAsync(campaign => campaign.Id == command.Id, cancellationToken);
        if (source is null)
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound));
        }

        if (!await dbContext.Templates.AnyAsync(template => template.Id == source.TemplateId && template.ArchivedAt == null, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.TemplateNotFound));
        }

        if (source.SegmentId is { } segmentId
            && !await dbContext.Segments.AnyAsync(segment => segment.Id == segmentId && segment.ArchivedAt == null, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.SegmentNotFound));
        }

        var userId = currentUser.RequireUserId();
        if (CampaignTargetingModes.RanksByScore(source.TargetingMode)
            && !await permissions.HasPermissionAsync(userId, tenantContext.OrganizationId, Permissions.InsightsMlRun, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.Forbidden(CampaignsErrorCodes.CampaignTargetingNotPermitted));
        }

        var localizer = localizerFactory.Create(ErrorTextResources.BaseName, ErrorTextResources.AssemblyName);
        var copyNameFormat = localizer[CampaignsTextKeys.CopyNameFormat].Value;
        var campaign = new Campaign
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = tenantContext.OrganizationId,
            Name = CampaignCopyNaming.Resolve(source.Name, command.Name, copyNameFormat),
            TemplateId = source.TemplateId,
            SegmentId = source.SegmentId,
            Status = CampaignStatuses.Draft,
            HoldoutShareBps = source.HoldoutShareBps,
            TargetingMode = source.TargetingMode,
            TargetingShareBps = source.TargetingShareBps,
            AttributionWindowDays = source.AttributionWindowDays,
            ConversionRule = source.ConversionRule,
            Source = CampaignSources.User,
        };
        campaign.HoldoutSeed = campaign.Id.ToString("D");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.Campaigns.Add(campaign);
        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignCopied,
            timeProvider,
            CampaignsAuditTargetTypes.Campaign,
            campaign.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var view = await CampaignLookup.FindViewAsync(dbContext, campaign.Id, cancellationToken);
        return view is null
            ? Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound))
            : Result<CampaignView>.Success(view);
    }
}
