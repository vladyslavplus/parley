using Parley.Insights.Domain.Ml;

namespace Parley.Insights.Features.Scoring.Shared;

/// <summary>
/// Visibility of the shared model registry. Platform models have no organization and are visible to every tenant; a
/// tenant-trained model is visible to its owning organization only.
/// </summary>
public static class ModelVersionVisibility
{
    public static IQueryable<ModelVersion> VisibleTo(this IQueryable<ModelVersion> query, Guid organizationId) =>
        query.Where(row => row.OrganizationId == null || row.OrganizationId == organizationId);
}
