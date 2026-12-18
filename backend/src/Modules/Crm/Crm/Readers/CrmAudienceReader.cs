using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Contracts.Metrics;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Readers;

/// <summary>
/// Keyset batches, counts and samples of the eligible contacts matching an audience filter, evaluated in PostgreSQL
/// over the crm schema only. The queries run on the context connection and enlist in its active transaction, so they
/// share the freeze session and its locks.
/// </summary>
public sealed class CrmAudienceReader(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICrmAudienceMetadataReader metadataReader) : ICrmAudienceReader
{
    private static readonly IReadOnlyDictionary<string, CrmCustomFieldMetadata> NoCustomFields =
        new Dictionary<string, CrmCustomFieldMetadata>(StringComparer.Ordinal);

    public async Task<IReadOnlyList<CrmAudienceRow>> ReadEligibleBatchAsync(
        CrmAudienceFilter filter,
        Guid? afterContactId,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (limit is < 1 or > CrmCustomerMetricsContract.MaximumBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        var metadata = await ReadCustomFieldsMetadataAsync(filter, cancellationToken);
        var (whereClause, compiledParameters) = CrmAudienceSqlCompiler.Compile(
            tenantContext.OrganizationId,
            filter,
            metadata);
        var parameters = new List<NpgsqlParameter>(compiledParameters);
        if (afterContactId is { } after)
        {
            parameters.Add(new NpgsqlParameter(AudienceSql.AfterParameter, NpgsqlDbType.Uuid) { Value = after });
        }

        parameters.Add(new NpgsqlParameter(AudienceSql.LimitParameter, NpgsqlDbType.Integer) { Value = limit });
        var sql = AudienceSql.Batch(whereClause, afterContactId is not null);
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var opened = await OpenIfClosedAsync(connection, cancellationToken);
        try
        {
            await using var command = CreateCommand(sql, parameters, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<CrmAudienceRow>();
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new CrmAudienceRow(
                    reader.GetGuid(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2)));
            }

            return rows;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    public async Task<CrmAudienceCountSample> CountAndSampleEligibleAsync(
        CrmAudienceFilter filter,
        int sampleSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (sampleSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleSize));
        }

        var metadata = await ReadCustomFieldsMetadataAsync(filter, cancellationToken);
        var countCompiled = CrmAudienceSqlCompiler.Compile(tenantContext.OrganizationId, filter, metadata);
        var count = await CountAsync(AudienceSql.Count(countCompiled.WhereClause), countCompiled.Parameters, cancellationToken);
        if (count == 0)
        {
            return new CrmAudienceCountSample(0, []);
        }

        var sampleCompiled = CrmAudienceSqlCompiler.Compile(tenantContext.OrganizationId, filter, metadata);
        var sampleParameters = new List<NpgsqlParameter>(sampleCompiled.Parameters)
        {
            new(AudienceSql.SampleSizeParameter, NpgsqlDbType.Integer) { Value = sampleSize },
        };
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var opened = await OpenIfClosedAsync(connection, cancellationToken);
        try
        {
            await using var command = CreateCommand(AudienceSql.Sample(sampleCompiled.WhereClause), sampleParameters, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var sample = new List<Guid>();
            while (await reader.ReadAsync(cancellationToken))
            {
                sample.Add(reader.GetGuid(0));
            }

            return new CrmAudienceCountSample(count, sample);
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<IReadOnlyDictionary<string, CrmCustomFieldMetadata>> ReadCustomFieldsMetadataAsync(
        CrmAudienceFilter filter,
        CancellationToken cancellationToken) =>
        HasCustomFields(filter)
            ? await metadataReader.ReadContactCustomFieldsAsync(cancellationToken)
            : NoCustomFields;

    private static bool HasCustomFields(CrmAudienceFilter filter) =>
        filter.CustomFields.Count > 0 || filter.Groups.Any(group => group is not null && HasCustomFields(group));

    private async Task<int> CountAsync(
        string sql,
        IReadOnlyList<NpgsqlParameter> parameters,
        CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var opened = await OpenIfClosedAsync(connection, cancellationToken);
        try
        {
            await using var command = CreateCommand(sql, parameters, connection);
            var value = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private NpgsqlCommand CreateCommand(
        string sql,
        IReadOnlyList<NpgsqlParameter> parameters,
        NpgsqlConnection connection)
    {
        var transaction = (NpgsqlTransaction?)dbContext.Database.CurrentTransaction?.GetDbTransaction();
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        return command;
    }

    private static async Task<bool> OpenIfClosedAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State == ConnectionState.Open)
        {
            return false;
        }

        await connection.OpenAsync(cancellationToken);
        return true;
    }
}
