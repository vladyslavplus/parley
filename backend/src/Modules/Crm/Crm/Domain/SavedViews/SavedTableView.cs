using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Crm.Domain.SavedViews;

/// <summary>A named table state, private to its user or shared across the organization.</summary>
public sealed class SavedTableView : BusinessEntity
{
    public Guid UserId { get; set; }

    public string TableKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Lowercase trimmed name that backs the per-scope unique index.</summary>
    public string NameNormalized { get; set; } = string.Empty;

    public bool IsShared { get; set; }

    public SavedTableViewState State { get; set; } = new();
}
