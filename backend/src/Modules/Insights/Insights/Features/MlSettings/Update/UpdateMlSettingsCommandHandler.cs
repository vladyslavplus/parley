using Mediator;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Contracts.Audit;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Contracts.Events;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.MlSettings.Shared;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Persistence;
using Parley.Insights.Shared;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Conventions;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.MlSettings.Update;

public sealed class UpdateMlSettingsCommandHandler(
    InsightsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IOrganizationCurrencyReader organizationCurrency,
    IModuleOutbox<InsightsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<UpdateMlSettingsCommand, Result<MlSettingsView>>
{
    public async ValueTask<Result<MlSettingsView>> Handle(UpdateMlSettingsCommand command, CancellationToken cancellationToken)
    {
        var actorId = currentUser.RequireUserId();
        var organizationId = tenantContext.OrganizationId;

        // Null or empty means the newest synced model. Any other version must be a model of that kind the registry holds.
        var requestedUplift = string.IsNullOrWhiteSpace(command.UpliftChange?.Version) ? null : command.UpliftChange!.Version;
        if (requestedUplift is not null && !await IsAvailableModelAsync(ScoringModelNames.Uplift, ScoreKinds.Uplift, requestedUplift, cancellationToken))
        {
            return Result<MlSettingsView>.Failure(Error.Validation(InsightsErrorCodes.MlSettingsModelUnknown));
        }

        var requestedClv = string.IsNullOrWhiteSpace(command.ClvChange?.Version) ? null : command.ClvChange!.Version;
        if (requestedClv is not null && !await IsAvailableModelAsync(ScoringModelNames.Clv, ScoreKinds.Clv, requestedClv, cancellationToken))
        {
            return Result<MlSettingsView>.Failure(Error.Validation(InsightsErrorCodes.MlSettingsModelUnknown));
        }

        if (command.ContactCost is { } contactCost && !IsValidContactCost(contactCost))
        {
            return Result<MlSettingsView>.Failure(Error.Validation(InsightsErrorCodes.MlSettingsContactCostInvalid));
        }

        if (command.ConversionValueChange?.Value is { } conversionValue && !IsValidConversionValue(conversionValue))
        {
            return Result<MlSettingsView>.Failure(Error.Validation(InsightsErrorCodes.MlSettingsConversionValueInvalid));
        }

        var setting = await dbContext.MlSettings.FirstOrDefaultAsync(cancellationToken);
        if (setting is null)
        {
            // A missing row is version 0; a client that read a row which no longer exists gets the conflict.
            if (command.Version != 0)
            {
                return Conflict();
            }

            setting = new MlSetting { OrganizationId = organizationId };
            dbContext.MlSettings.Add(setting);
        }
        else
        {
            dbContext.Entry(setting).Property<uint>(PersistenceConstants.XminPropertyName).OriginalValue = command.Version;
        }

        setting.MlEnabled = command.MlEnabled;
        if (command.UpliftChange is not null)
        {
            setting.ActiveUpliftVersion = requestedUplift;
        }

        if (command.ClvChange is not null)
        {
            setting.ActiveClvVersion = requestedClv;
        }

        if (command.ContactCost is { } newCost)
        {
            setting.ContactCost = newCost;
        }

        if (command.ConversionValueChange is not null)
        {
            setting.DefaultConversionValue = command.ConversionValueChange.Value;
        }

        setting.UpdatedBy = actorId;
        outbox.AddAuditRecorded(actorId, organizationId, InsightsAuditActions.MlSettingsChanged, timeProvider, InsightsAuditTargetTypes.MlSettings, setting.Id);
        outbox.Add(new MlSettingsChanged
        {
            OrganizationId = organizationId,
            MlEnabled = command.MlEnabled,
            ActiveUpliftVersion = setting.ActiveUpliftVersion,
            ActiveClvVersion = setting.ActiveClvVersion,
            ChangedByUserId = actorId,
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first writes of one organization race for its only settings row: the loser sees the same conflict.
            return Conflict();
        }

        return Result<MlSettingsView>.Success(await MlSettingsLookup.FindViewAsync(dbContext, organizationCurrency, cancellationToken));
    }

    private static bool IsValidContactCost(decimal value) =>
        value is >= 0m and <= InsightsLimits.MaximumEconomicAmount
        && decimal.Round(value, InsightsLimits.EconomicDecimalPlaces) == value;

    private static bool IsValidConversionValue(decimal value) =>
        value is > 0m and <= InsightsLimits.MaximumEconomicAmount
        && decimal.Round(value, InsightsLimits.EconomicDecimalPlaces) == value;

    /// <summary>True when the last successful sync reported the version as an available model of the kind the organization may see.</summary>
    private Task<bool> IsAvailableModelAsync(string modelName, string kind, string version, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        return dbContext.ModelVersions
            .VisibleTo(organizationId)
            .AnyAsync(
                model => model.ModelName == modelName
                    && model.Kind == kind
                    && model.Version == version
                    && model.IsAvailable,
                cancellationToken);
    }

    private static Result<MlSettingsView> Conflict() =>
        Result<MlSettingsView>.Failure(Error.Conflict(InsightsErrorCodes.MlSettingsVersionConflict));
}
