namespace Parley.Crm.Options;

/// <summary>Settings of the order records. Bind to the <c>Crm:Orders</c> section.</summary>
public sealed class CrmOrderOptions
{
    public const string SectionName = "Crm:Orders";

    /// <summary>Longest a recorded order instant may lie ahead of the server clock, to absorb clock skew between browser and server.</summary>
    public static readonly TimeSpan MaximumFutureTolerance = TimeSpan.FromDays(1);

    /// <summary>Default of <see cref="FutureTolerance"/>.</summary>
    public static readonly TimeSpan DefaultFutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>How far ahead of the server clock an order instant may lie.</summary>
    public TimeSpan FutureTolerance { get; set; } = DefaultFutureTolerance;
}
