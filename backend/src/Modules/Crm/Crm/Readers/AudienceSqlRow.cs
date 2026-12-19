namespace Parley.Crm.Readers;

/// <summary>Unmapped row of the audience batch statement.</summary>
public sealed class AudienceSqlRow
{
    public Guid ContactId { get; set; }

    public string? Email { get; set; }

    public string? EmailNormalized { get; set; }
}
