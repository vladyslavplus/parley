using System.Globalization;
using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Parley.Api.Hangfire;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Localization;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Imports;

/// <summary>
/// Retry semantics of the CSV import job: a failed attempt keeps the import running while
/// Hangfire still has retries, and only the final attempt marks it failed with the processing code.
/// </summary>
public sealed class CrmImportJobRetryTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string RetryCountParameter = "RetryCount";
    private const int ImportLifetimeHours = 1;
    private const string BatchSizeConfigurationKey = $"{CrmImportOptions.SectionName}:BatchSize";
    private const string BatchSizeValue = "2";
    private const int TotalRows = 3;
    private const int AlreadyProcessedRows = 2;

    private IdentityApiFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(postgres, mailpit);
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task JobFailure_StaysRunningWhileRetryRemains_AndFailsOnFinalAttempt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        var importId = Guid.CreateVersion7();
        using (var scope = _factory.Services.CreateScope())
        {
            var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<CrmImportStorage>();
            tenant.Set(owner.OrganizationId);
            try
            {
                var import = new CrmImport(
                    owner.OrganizationId,
                    owner.UserId,
                    CrmImportKinds.Contacts,
                    CrmImportDuplicateModes.Skip,
                    CrmImportDelimiters.Comma,
                    CultureCodes.English,
                    "[]",
                    1,
                    now.AddHours(ImportLifetimeHours));
                import.Id = importId;
                import.SourceFileName = CrmImportFiles.SourceFileNameFor(import.Id);
                db.CrmImports.Add(import);
                await db.SaveChangesAsync(token);
                Directory.CreateDirectory(storage.Root);
                await File.WriteAllTextAsync(
                    storage.PathFor(import.SourceFileName),
                    "first_name\nOlena",
                    token);
            }
            finally
            {
                tenant.Clear();
            }
        }

        var configuredRetryAttempts = _factory.Services
            .GetRequiredService<IOptions<HangfireOptions>>()
            .Value.RetryAttempts;
        configuredRetryAttempts.Should().BeGreaterThan(0).And.BeLessThan(10);

        await InvokeFailingAttemptAsync(owner.OrganizationId, importId, 0, token);
        var afterFirstFailure = await ReadImportAsync(owner.OrganizationId, importId, token);
        afterFirstFailure.Status.Should().Be(CrmImportStatuses.Running);
        afterFirstFailure.ErrorCode.Should().BeNull();

        await InvokeFailingAttemptAsync(owner.OrganizationId, importId, configuredRetryAttempts - 1, token);
        var afterRetryableFailure = await ReadImportAsync(owner.OrganizationId, importId, token);
        afterRetryableFailure.Status.Should().Be(CrmImportStatuses.Running);
        afterRetryableFailure.ErrorCode.Should().BeNull();

        await InvokeFailingAttemptAsync(owner.OrganizationId, importId, configuredRetryAttempts, token);
        var afterFinalFailure = await ReadImportAsync(owner.OrganizationId, importId, token);
        afterFinalFailure.Status.Should().Be(CrmImportStatuses.Failed);
        afterFinalFailure.ErrorCode.Should().Be(CrmErrorCodes.ImportProcessingFailed);
    }

    [Fact]
    public async Task Resume_RebuildsPriorBatchErrorsInErrorReport()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraConfiguration: new Dictionary<string, string?>
            {
                [BatchSizeConfigurationKey] = BatchSizeValue,
            });
        var owner = await IdentitySetup.CreateOwnerAsync(factory, mailpit, token);
        using var admin = CrmApi.Client(factory, owner.AccessToken);
        await CrmApi.CreateContactAsync(
            admin,
            ContactFaker.Create() with { FirstName = "Petro", LastName = "Shevchenko", Email = "petro@example.test" },
            token);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var importId = Guid.CreateVersion7();
        var mapping = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["first_name"] = "first_name",
            ["email"] = "email",
        });
        using (var scope = factory.Services.CreateScope())
        {
            var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<CrmImportStorage>();
            tenant.Set(owner.OrganizationId);
            try
            {
                var import = new CrmImport(
                    owner.OrganizationId,
                    owner.UserId,
                    CrmImportKinds.Contacts,
                    CrmImportDuplicateModes.Skip,
                    CrmImportDelimiters.Comma,
                    CultureCodes.English,
                    mapping,
                    TotalRows,
                    now.AddHours(ImportLifetimeHours));
                import.Id = importId;
                import.SourceFileName = CrmImportFiles.SourceFileNameFor(import.Id);
                import.Status = CrmImportStatuses.Running;
                import.ProcessedRows = AlreadyProcessedRows;
                import.CreatedRows = 1;
                import.FailedRows = 1;
                db.CrmImports.Add(import);
                await db.SaveChangesAsync(token);
                Directory.CreateDirectory(storage.Root);
                await File.WriteAllTextAsync(
                    storage.PathFor(import.SourceFileName),
                    string.Join(
                        "\n",
                        "first_name,email",
                        ",bad-email",
                        "Petro,petro@example.test",
                        "Olena,olena@example.test"),
                    token);
            }
            finally
            {
                tenant.Clear();
            }
        }

        using (var scope = factory.Services.CreateScope())
        {
            var job = ActivatorUtilities.CreateInstance<CrmImportJob>(scope.ServiceProvider);
            await job.ExecuteAsync(owner.OrganizationId, importId, token);
        }

        var completed = await CrmImportApi.StatusAsync(admin, CrmImportKinds.Contacts, importId, token);
        completed.GetProperty("status").GetString().Should().Be(CrmImportStatuses.Completed);
        completed.GetProperty("processedRows").GetInt32().Should().Be(TotalRows);
        completed.GetProperty("failedRows").GetInt32().Should().Be(1);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeTrue();

        var download = await CrmImportApi.DownloadErrorsAsync(admin, CrmImportKinds.Contacts, importId, token);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await download.Content.ReadAsStringAsync(token);
        report.Should().Contain($"2,email,{CrmErrorCodes.ImportEmailInvalid}");
    }

    private async Task InvokeFailingAttemptAsync(
        Guid organizationId,
        Guid importId,
        int retryCount,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<CrmImportJob>(scope.ServiceProvider);
        var performContext = CreatePerformContext(organizationId, importId, retryCount);
        Func<Task> attempt = () => job.ExecuteAsync(organizationId, importId, performContext, cancellationToken);
        await attempt.Should().ThrowAsync<JsonException>();
    }

    private PerformContext CreatePerformContext(Guid organizationId, Guid importId, int retryCount)
    {
        var connection = new RetryCountStorageConnection(retryCount.ToString(CultureInfo.InvariantCulture));
        var job = Job.FromExpression<CrmImportJob>(
            instance => instance.ExecuteAsync(organizationId, importId, null, CancellationToken.None));
        var backgroundJob = new BackgroundJob(
            $"retry-test-{Guid.CreateVersion7():N}",
            job,
            _factory.Clock.GetUtcNow().UtcDateTime);
        return new PerformContext(null, connection, backgroundJob, new JobCancellationToken(false));
    }

    private async Task<CrmImport> ReadImportAsync(Guid organizationId, Guid importId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.CrmImports.AsNoTracking().SingleAsync(row => row.Id == importId, cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }
}
