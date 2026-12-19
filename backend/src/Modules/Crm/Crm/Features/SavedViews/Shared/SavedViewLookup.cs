using Microsoft.EntityFrameworkCore;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Crm.Features.SavedViews.Shared;

/// <summary>Reads a saved view with its row version and owner flag.</summary>
internal static class SavedViewLookup
{
    public static async Task<SavedTableViewDto?> FindViewAsync(
        CrmDbContext dbContext,
        Guid id,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.SavedTableViews
            .AsNoTracking()
            .Where(view => view.Id == id)
            .Select(view => new
            {
                View = view,
                Version = EF.Property<uint>(view, PersistenceConstants.XminPropertyName),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : ToDto(row.View, userId, row.Version);
    }

    public static SavedTableViewDto ToDto(SavedTableView view, Guid userId, uint version) =>
        new(view.Id, view.TableKey, view.Name, view.IsShared, view.UserId == userId, view.State, version);
}
