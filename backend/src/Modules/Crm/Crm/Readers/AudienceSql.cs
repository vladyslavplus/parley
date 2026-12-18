using Parley.Crm.Persistence;

namespace Parley.Crm.Readers;

/// <summary>
/// Statements of the audience reader over the contacts table. The WHERE clause is built by
/// <see cref="CrmAudienceSqlCompiler"/> and only references parameters; the reader adds the keyset, limit and sample
/// parameters. Parameters: the compiled filter parameters plus after contact id, limit or sample size.
/// </summary>
public static class AudienceSql
{
    public const string AfterParameter = "after";

    public const string LimitParameter = "limit";

    public const string SampleSizeParameter = "sample_size";

    private const string Contacts = "\"" + CrmSchemaNames.Schema + "\".\"" + CrmSchemaNames.ContactsTable + "\"";

    public static string Count(string whereClause) =>
        $"SELECT COUNT(*)::int AS \"Value\" FROM {Contacts} c WHERE {whereClause}";

    public static string Sample(string whereClause) =>
        $"SELECT c.\"id\" AS \"Value\" FROM {Contacts} c WHERE {whereClause} ORDER BY c.\"id\" LIMIT @{SampleSizeParameter}";

    public static string Batch(string whereClause, bool hasAfterContactId)
    {
        var keyset = hasAfterContactId
            ? $" AND c.\"id\" > @{AfterParameter}"
            : string.Empty;
        return $"SELECT c.\"id\" AS \"contact_id\", c.\"email\" AS \"email\", c.\"email_normalized\" AS \"email_normalized\""
            + $" FROM {Contacts} c WHERE {whereClause}{keyset} ORDER BY c.\"id\" LIMIT @{LimitParameter}";
    }
}
