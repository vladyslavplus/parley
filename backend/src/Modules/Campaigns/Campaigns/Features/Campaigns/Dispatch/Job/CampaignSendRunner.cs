using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Dispatch.Claims;
using Parley.Campaigns.Features.Campaigns.Dispatch.Outcomes;
using Parley.Campaigns.Features.Campaigns.Dispatch.Pacing;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Sending.Mail;
using Parley.Campaigns.Sending.Messages;
using Parley.Campaigns.Sending.Unsubscribe;
using Parley.Campaigns.Templates.Model;
using Parley.Crm.Contracts.Recipients;
using Parley.SharedKernel.Configuration;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Dispatch.Job;

/// <summary>
/// Sends a sending campaign batch by batch until nothing is claimable, then tries to complete it. Each batch is claimed
/// under a lease first, then rendered and sent outside any transaction, and each outcome is recorded on its own. A
/// send whose outcome cannot be known is never repeated.
/// </summary>
public sealed class CampaignSendRunner(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    CampaignSendClaimer claimer,
    CampaignSendRecorder recorder,
    CampaignSendCompletion completion,
    CampaignSendPacer pacer,
    CampaignMessageRenderer renderer,
    ICampaignMailSender smtpMailSender,
    DemoCampaignMailSender demoMailSender,
    ICrmRecipientProfileReader profiles,
    UnsubscribeTokenCodec tokens,
    IOptions<CampaignsSendOptions> options,
    IOptions<PlatformOptions> platform,
    ILogger<CampaignSendRunner> logger)
{
    private readonly CampaignsSendOptions _options = options.Value;
    private readonly PlatformOptions _platform = platform.Value;

    public async Task RunAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var campaign = await dbContext.Campaigns
            .AsNoTracking()
            .Where(row => row.Id == campaignId)
            .Select(row => new { row.Status, row.TemplateId, row.Source })
            .FirstOrDefaultAsync(cancellationToken);
        if (campaign is null || campaign.Status != CampaignStatuses.Sending)
        {
            return;
        }

        // Historic demo campaigns are submitted to the demo sender, never to the mail server. The rest of the send is the same.
        var demo = campaign.Source == CampaignSources.DemoSeed;

        var template = await dbContext.Templates
            .AsNoTracking()
            .Where(row => row.Id == campaign.TemplateId)
            .Select(row => new { row.SubjectLiquid, row.BodyLiquid })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("The campaign template no longer exists.");
        var compiled = renderer.Compile(template.SubjectLiquid, template.BodyLiquid);
        if (!compiled.IsSuccess)
        {
            throw new InvalidOperationException("A saved campaign template no longer compiles.");
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await IsSendingAsync(campaignId, cancellationToken))
            {
                return;
            }

            await claimer.ExpireLeasesAsync(campaignId, cancellationToken);
            var batch = await claimer.ClaimBatchAsync(campaignId, cancellationToken);
            if (batch.Claimed == 0)
            {
                break;
            }

            // The loop continues on the claimed count, not the sendable one: a batch of suppressed recipients is progress.
            if (batch.Sendable.Count == 0)
            {
                continue;
            }

            var profileRows = await profiles.ReadBatchAsync(batch.Sendable.Select(send => send.ContactId).Distinct().ToList(), cancellationToken);
            var profilesByContact = profileRows.ToDictionary(row => row.ContactId);
            for (var index = 0; index < batch.Sendable.Count; index++)
            {
                var paused = await SendOneAsync(campaignId, batch.Sendable[index], profilesByContact, compiled.Value!, demo, cancellationToken);
                if (paused)
                {
                    await claimer.ReleaseUnsubmittedClaimsAsync(campaignId, RemainingSendIds(batch.Sendable, index), CancellationToken.None);
                    return;
                }
            }
        }

        await completion.TryCompleteAsync(campaignId, cancellationToken);
    }

    private Task<bool> IsSendingAsync(Guid campaignId, CancellationToken cancellationToken) =>
        dbContext.Campaigns
            .AsNoTracking()
            .AnyAsync(campaign => campaign.Id == campaignId && campaign.Status == CampaignStatuses.Sending, cancellationToken);

    private static List<Guid> RemainingSendIds(IReadOnlyList<ClaimedSend> sendable, int start)
    {
        var ids = new List<Guid>(sendable.Count - start);
        for (var index = start; index < sendable.Count; index++)
        {
            ids.Add(sendable[index].SendId);
        }

        return ids;
    }

    /// <summary>Sends one claimed mail; returns true when the campaign is paused and the current claim was not submitted.</summary>
    private async Task<bool> SendOneAsync(
        Guid campaignId,
        ClaimedSend send,
        IReadOnlyDictionary<Guid, CrmRecipientProfileRow> profilesByContact,
        CompiledCampaignTemplate template,
        bool demo,
        CancellationToken cancellationToken)
    {
        // Recorded outcomes run under CancellationToken.None: a shutdown must not drop a sent message's record.
        if (!profilesByContact.TryGetValue(send.ContactId, out var profile)
            || string.IsNullOrEmpty(send.Address)
            || !MailboxAddress.TryParse(send.Address, out _))
        {
            await recorder.MarkFailedAsync(send, CampaignsErrorCodes.SendRecipientUnavailable, CancellationToken.None);
            return false;
        }

        var token = tokens.Issue(tenantContext.OrganizationId, campaignId, send.ContactId);
        var pageUrl = UnsubscribeLinks.BuildPage(_platform.PublicWebBaseUrl, send.Locale, token);
        var oneClickUrl = UnsubscribeLinks.BuildOneClick(_options.PublicApiBaseUrl, token);
        var model = new TemplateModel(
            new ContactTemplateModel(profile.FirstName, profile.LastName),
            new CompanyTemplateModel(profile.CompanyName),
            pageUrl);
        var rendered = await renderer.RenderAsync(template, model, cancellationToken);
        if (!rendered.IsSuccess)
        {
            await recorder.MarkFailedAsync(send, rendered.Error!.Code, CancellationToken.None);
            return false;
        }

        if (!await IsSendingAsync(campaignId, cancellationToken))
        {
            return true;
        }

        // The pacer limits the mail server only. The demo sender opens no connection, so its sends are not paced.
        if (!demo)
        {
            await pacer.WaitTurnAsync(cancellationToken);
        }

        // The renewal is the submission stamp: a claim whose lease already ended is not submitted, and the expiry sweep
        // returns it to the pool because no submission was stamped. It also re-checks the campaign is still sending, so
        // a pause that commits before the renewal stops the mail here.
        if (!await claimer.RenewLeaseAsync(campaignId, send, cancellationToken))
        {
            return !await IsSendingAsync(campaignId, cancellationToken);
        }

        var message = new CampaignMailMessage(
            send.MessageId,
            send.Address,
            rendered.Value!.Subject,
            rendered.Value.HtmlBody,
            rendered.Value.PlainTextBody,
            oneClickUrl,
            send.Locale);

        CampaignMailOutcome outcome;
        try
        {
            outcome = demo
                ? await demoMailSender.SendAsync(message, cancellationToken)
                : await smtpMailSender.SendAsync(message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The claim stays claimed. Its lease ends, and the sweep turns it into unknown; it is never sent again.
            throw;
        }
        catch (Exception exception)
        {
            // Only the exception type is logged: its message may carry the address or the server name.
            logger.LogWarning("Mail submission for claim {SendId} failed with {ExceptionType}; the outcome is unknown.", send.SendId, exception.GetType().Name);
            outcome = CampaignMailOutcome.Unknown;
        }

        switch (outcome)
        {
            case CampaignMailOutcome.Accepted:
                await recorder.MarkSentAsync(campaignId, send, CancellationToken.None);
                break;
            case CampaignMailOutcome.NotAccepted:
                await recorder.MarkNotAcceptedAsync(send, _options.MaxAttempts, CampaignsErrorCodes.SendMailUnavailable, CancellationToken.None);
                break;
            default:
                await recorder.MarkUnknownAsync(send, CampaignsErrorCodes.SendResultUnknown, CancellationToken.None);
                break;
        }

        return false;
    }
}
