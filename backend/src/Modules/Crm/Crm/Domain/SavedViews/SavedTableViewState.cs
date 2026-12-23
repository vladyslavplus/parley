namespace Parley.Crm.Domain.SavedViews;

/// <summary>Typed table state stored with a saved view: filters, sort, page size, density and hidden columns.</summary>
public sealed class SavedTableViewState
{
    /// <summary>Filter values keyed by the table's allowed filter key.</summary>
    public Dictionary<string, string> Filters { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Selected sort field, or null for the table default.</summary>
    public string? Sort { get; set; }

    /// <summary><c>asc</c> or <c>desc</c>, or null for the table default.</summary>
    public string? Order { get; set; }

    /// <summary>Rows per page: 20, 50 or 100.</summary>
    public int? PageSize { get; set; }

    /// <summary><c>compact</c> or <c>comfortable</c>, or null for the default density.</summary>
    public string? Density { get; set; }

    /// <summary>Column keys hidden in the table.</summary>
    public List<string> HiddenColumns { get; set; } = [];
}
