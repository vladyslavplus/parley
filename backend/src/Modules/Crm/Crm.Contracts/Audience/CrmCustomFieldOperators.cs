namespace Parley.Crm.Contracts.Audience;

/// <summary>Operators of a contact custom field audience filter.</summary>
public static class CrmCustomFieldOperators
{
    public const string Eq = "eq";

    public const string Neq = "neq";

    public const string Contains = "contains";

    public const string Gt = "gt";

    public const string Gte = "gte";

    public const string Lt = "lt";

    public const string Lte = "lte";

    public const string IsSet = "is_set";

    public const string IsNotSet = "is_not_set";

    /// <summary>Every supported operator, in declaration order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Eq, Neq, Contains, Gt, Gte, Lt, Lte, IsSet, IsNotSet,
    ];

    /// <summary>True when the operator compares against a submitted value.</summary>
    public static bool RequiresValue(string? value) => value is not (IsSet or IsNotSet);
}
