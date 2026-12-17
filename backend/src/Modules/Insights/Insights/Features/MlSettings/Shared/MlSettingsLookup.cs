using Microsoft.EntityFrameworkCore;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Insights.Features.MlSettings.Shared;

/// <summary>
/// Reads the ML settings view, with the effective model of each kind from the one resolver the runs use. A missing row reads
/// as ML off with version 0, no stored choice, zero cost and no default conversion value; the effective models still follow
/// the newest synced versions. The currency is the one the organization works in.
/// </summary>
public static class MlSettingsLookup
{
    public static async Task<MlSettingsView> FindViewAsync(
        InsightsDbContext dbContext,
        IOrganizationCurrencyReader organizationCurrency,
        CancellationToken cancellationToken)
    {
        var setting = await dbContext.MlSettings.AsNoTracking()
            .Select(row => new
            {
                row.MlEnabled,
                row.ActiveUpliftVersion,
                row.ActiveClvVersion,
                row.ContactCost,
                row.DefaultConversionValue,
                Version = EF.Property<uint>(row, PersistenceConstants.XminPropertyName),
            })
            .FirstOrDefaultAsync(cancellationToken);

        var effective = await ActiveModelResolver.ReadEffectiveAsync(
            dbContext,
            dbContext.TenantContext.OrganizationId,
            setting?.ActiveUpliftVersion,
            setting?.ActiveClvVersion,
            cancellationToken);
        var currency = await organizationCurrency.ReadAsync(cancellationToken) ?? string.Empty;

        return setting is null
            ? new MlSettingsView(false, null, null, 0, effective.Uplift, effective.Clv, 0m, null, currency)
            : new MlSettingsView(
                setting.MlEnabled,
                setting.ActiveUpliftVersion,
                setting.ActiveClvVersion,
                setting.Version,
                effective.Uplift,
                effective.Clv,
                setting.ContactCost,
                setting.DefaultConversionValue,
                currency);
    }
}
