namespace Parley.Crm.Contracts.Audience;

/// <summary>How a contact audience filter combines its criteria.</summary>
public static class CrmAudienceMatchModes
{
    /// <summary>Every criterion of the group must hold.</summary>
    public const string All = "all";

    /// <summary>At least one criterion of the group must hold.</summary>
    public const string Any = "any";
}
