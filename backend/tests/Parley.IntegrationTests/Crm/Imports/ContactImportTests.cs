using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parley.Api.Controllers.Crm;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Persistence;
using Parley.Crm.Shared.CustomFields;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Persistence;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Localization;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Imports;

/// <summary>
/// Contact CSV imports: preview counts and localized errors, background creation with source,
/// custom fields, activities and audit, duplicate skip/update, idempotent replay, enqueue failure
/// compensation, tenant and scope isolation, requester-only access, formula-safe error reports
/// and cleanup expiry.
/// </summary>
public sealed class ContactImportTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string Kind = CrmImportKinds.Contacts;
    private static readonly TimeSpan BeyondExpiry = TimeSpan.FromHours(25);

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
    public async Task Preview_ReportsCountsSampleRowsAndLocalizedErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await CrmApi.CreateContactAsync(
            admin,
            ContactFaker.Create() with { FirstName = "Existing", LastName = "Contact", Email = "existing@example.test" },
            token);
        var csv = string.Join(
            "\n",
            "first_name,last_name,email,country",
            "Olena,Kovalenko,olena@example.test,ua",
            "Existing,Contact,existing@example.test,GB",
            ",Bad,bad-email,UKR");
        var body = CrmImportApi.Body(
            csv,
            new Dictionary<string, string>
            {
                ["first_name"] = "first_name",
                ["last_name"] = "last_name",
                ["email"] = "email",
                ["country"] = "country",
            });

        var response = await CrmImportApi.PreviewAsync(admin, Kind, body, token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = await AuthTestClient.ReadJsonAsync(response, token);
        preview.GetProperty("kind").GetString().Should().Be(Kind);
        preview.GetProperty("totalRows").GetInt32().Should().Be(3);
        preview.GetProperty("validRows").GetInt32().Should().Be(2);
        preview.GetProperty("createRows").GetInt32().Should().Be(1);
        preview.GetProperty("updateRows").GetInt32().Should().Be(0);
        preview.GetProperty("duplicateRows").GetInt32().Should().Be(1);
        preview.GetProperty("invalidRows").GetInt32().Should().Be(1);
        preview.GetProperty("hasMoreErrors").GetBoolean().Should().BeFalse();

        var samples = preview.GetProperty("sampleRows");
        samples.GetArrayLength().Should().Be(3);
        samples[0].GetProperty("rowNumber").GetInt32().Should().Be(2);
        samples[0].GetProperty("action").GetString().Should().Be(CrmImportRowActions.Create);
        samples[0].GetProperty("identifier").GetString().Should().Be("olena@example.test");
        samples[0].GetProperty("summary").GetString().Should().Be("Will be created.");
        samples[0].GetProperty("values").GetProperty("first_name").GetString().Should().Be("Olena");
        samples[1].GetProperty("action").GetString().Should().Be(CrmImportRowActions.Skip);
        samples[2].GetProperty("action").GetString().Should().Be(CrmImportRowActions.Error);

        var errors = preview.GetProperty("errors");
        errors.GetArrayLength().Should().Be(3);
        errors.EnumerateArray().Should().Contain(error =>
            error.GetProperty("field").GetString() == "first_name"
            && error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportFieldRequired
            && error.GetProperty("message").GetString() == "This field is required."
            && error.GetProperty("rawIdentifier").GetString() == "bad-email");
        errors.EnumerateArray().Should().Contain(error =>
            error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportEmailInvalid);
        errors.EnumerateArray().Should().Contain(error =>
            error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportCountryInvalid);

        using var ukrainianAdmin = IdentityApi.CreateAuthorizedClient(_factory, CultureCodes.Ukrainian, owner.AccessToken);
        var localized = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(ukrainianAdmin, Kind, body, token),
            token);
        localized.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportFieldRequired
            && error.GetProperty("message").GetString() == "Це поле обов'язкове.");
        localized.GetProperty("sampleRows")[0].GetProperty("summary").GetString().Should().Be("Буде створено.");
    }

    [Fact]
    public async Task StartAndJob_CreateContactsWithSourceCustomFieldsActivitiesAndAudit()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await CreateContactCustomFieldAsync(admin, "score", "number", token);
        var csv = string.Join(
            "\n",
            "first_name,last_name,email,country,score",
            "Olena,Kovalenko,olena@example.test,ua,10",
            "Petro,Shevchenko,petro@example.test,gb,20.5");
        var body = CrmImportApi.Body(
            csv,
            new Dictionary<string, string>
            {
                ["first_name"] = "first_name",
                ["last_name"] = "last_name",
                ["email"] = "email",
                ["country"] = "country",
                ["custom_field:score"] = "score",
            });

        var start = await CrmImportApi.StartAsync(admin, Kind, null, body, token);
        start.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var importId = await CrmImportApi.ImportIdOfAsync(start, token);
        var completed = await CrmImportApi.WaitForCompletedAsync(admin, Kind, importId, token);

        completed.GetProperty("status").GetString().Should().Be(CrmImportStatuses.Completed);
        completed.GetProperty("kind").GetString().Should().Be(Kind);
        completed.GetProperty("totalRows").GetInt32().Should().Be(2);
        completed.GetProperty("processedRows").GetInt32().Should().Be(2);
        completed.GetProperty("createdRows").GetInt32().Should().Be(2);
        completed.GetProperty("updatedRows").GetInt32().Should().Be(0);
        completed.GetProperty("skippedRows").GetInt32().Should().Be(0);
        completed.GetProperty("failedRows").GetInt32().Should().Be(0);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeFalse();

        var contacts = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Source == ContactSources.CsvImport)
            .OrderBy(contact => contact.Email)
            .ToListAsync(token));
        contacts.Should().HaveCount(2);
        contacts.Should().OnlyContain(contact => contact.OwnerUserId == owner.UserId);
        var olena = contacts.Single(contact => contact.Email == "olena@example.test");
        olena.Country.Should().Be("UA");
        olena.EmailNormalized.Should().Be("olena@example.test");
        CustomFieldValues.ToMap(olena.CustomFields)["score"].GetDecimal().Should().Be(10m);
        var petro = contacts.Single(contact => contact.Email == "petro@example.test");
        CustomFieldValues.ToMap(petro.CustomFields)["score"].GetDecimal().Should().Be(20.5m);

        var activities = await ReadAsync(owner.OrganizationId, db => db.Activities
            .Where(activity => activity.Type == ActivityTypes.ContactCreated)
            .Select(activity => activity.ContactId)
            .ToListAsync(token));
        activities.Should().BeEquivalentTo(contacts.Select(contact => (Guid?)contact.Id));

        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        using var scope = _factory.Services.CreateScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var actions = await identity.AuditEvents
            .IgnoreQueryFilters()
            .Where(audit => audit.TargetId == importId)
            .Select(audit => audit.Action)
            .ToListAsync(token);
        actions.Should().ContainSingle(action => action == CrmAuditActions.ContactsImported);
    }

    [Fact]
    public async Task DuplicateMode_SkipKeepsExistingContact_AndUpdateChangesOnlyMappedValues()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await CreateContactCustomFieldAsync(admin, "score", "number", token);
        var existingBody = ContactFaker.Create() with
        {
            FirstName = "Old",
            LastName = "Name",
            Email = "existing@example.test",
            City = "Kyiv",
            CustomFields = new Dictionary<string, JsonElement> { ["score"] = JsonSerializer.SerializeToElement(5) },
        };
        var existingId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, existingBody, token));
        var csv = string.Join(
            "\n",
            "first_name,last_name,email,city,score",
            "New,Updated,existing@example.test,,12");
        var mapping = new Dictionary<string, string>
        {
            ["first_name"] = "first_name",
            ["last_name"] = "last_name",
            ["email"] = "email",
            ["city"] = "city",
            ["custom_field:score"] = "score",
        };

        var skipId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, CrmImportApi.Body(csv, mapping, duplicateMode: "skip"), token),
            token);
        var skipped = await CrmImportApi.WaitForCompletedAsync(admin, Kind, skipId, token);
        skipped.GetProperty("skippedRows").GetInt32().Should().Be(1);
        skipped.GetProperty("updatedRows").GetInt32().Should().Be(0);
        var afterSkip = await ReadContactAsync(owner.OrganizationId, existingId, token);
        afterSkip.FirstName.Should().Be("Old");
        afterSkip.City.Should().Be("Kyiv");
        CustomFieldValues.ToMap(afterSkip.CustomFields)["score"].GetDecimal().Should().Be(5m);

        var updateId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, CrmImportApi.Body(csv, mapping, duplicateMode: "update"), token),
            token);
        var updated = await CrmImportApi.WaitForCompletedAsync(admin, Kind, updateId, token);
        updated.GetProperty("updatedRows").GetInt32().Should().Be(1);
        updated.GetProperty("createdRows").GetInt32().Should().Be(0);
        var afterUpdate = await ReadContactAsync(owner.OrganizationId, existingId, token);
        afterUpdate.FirstName.Should().Be("New");
        afterUpdate.LastName.Should().Be("Updated");
        afterUpdate.Email.Should().Be("existing@example.test");
        afterUpdate.City.Should().Be("Kyiv");
        afterUpdate.Source.Should().Be(ContactSources.Manual);
        CustomFieldValues.ToMap(afterUpdate.CustomFields)["score"].GetDecimal().Should().Be(12m);
    }

    [Fact]
    public async Task SoftDeletedCsvContactExternalRef_IsReportedAndOtherRowsStillImport()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var mapping = new Dictionary<string, string>
        {
            ["first_name"] = "first_name",
            ["email"] = "email",
            ["external_ref"] = "external_ref",
        };
        var firstCsv = string.Join(
            "\n",
            "first_name,email,external_ref",
            "Deleted,deleted@example.test,ext-deleted");
        var firstId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, CrmImportApi.Body(firstCsv, mapping), token),
            token);
        await CrmImportApi.WaitForCompletedAsync(admin, Kind, firstId, token);
        var deletedContactId = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.ExternalRef == "ext-deleted")
            .Select(contact => contact.Id)
            .SingleAsync(token));
        await ReadAsync(owner.OrganizationId, async db =>
        {
            await db.Contacts
                .Where(contact => contact.Id == deletedContactId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(contact => contact.DeletedAt, _factory.Clock.GetUtcNow().UtcDateTime),
                    token);
            return true;
        });

        var secondCsv = string.Join(
            "\n",
            "first_name,email,external_ref",
            "Again,again@example.test,ext-deleted",
            "Valid,valid@example.test,ext-valid");
        var body = CrmImportApi.Body(secondCsv, mapping);
        var preview = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(admin, Kind, body, token),
            token);
        preview.GetProperty("invalidRows").GetInt32().Should().Be(1);
        preview.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("rowNumber").GetInt32() == 2
            && error.GetProperty("field").GetString() == "external_ref"
            && error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportContactDeleted);

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, body, token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(admin, Kind, importId, token);
        completed.GetProperty("status").GetString().Should().Be(CrmImportStatuses.Completed);
        completed.GetProperty("failedRows").GetInt32().Should().Be(1);
        completed.GetProperty("createdRows").GetInt32().Should().Be(1);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeTrue();

        var download = await CrmImportApi.DownloadErrorsAsync(admin, Kind, importId, token);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await download.Content.ReadAsStringAsync(token);
        report.Should().Contain(CrmErrorCodes.ImportContactDeleted);
        var validCreated = await ReadAsync(owner.OrganizationId, db => db.Contacts.AnyAsync(
            contact => contact.ExternalRef == "ext-valid" && contact.DeletedAt == null,
            token));
        validCreated.Should().BeTrue();
        var deletedCount = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .IgnoreQueryFilters()
            .CountAsync(contact => contact.ExternalRef == "ext-deleted", token));
        deletedCount.Should().Be(1);
    }

    [Fact]
    public async Task Start_IdempotencyKeyReplayReturnsSameImportAndStoresOneRow()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var csv = "first_name,email\nOlena,olena@example.test";
        var mapping = new Dictionary<string, string> { ["first_name"] = "first_name", ["email"] = "email" };
        var key = Guid.NewGuid().ToString("N");

        var first = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, key, CrmImportApi.Body(csv, mapping), token),
            token);
        var second = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, key, CrmImportApi.Body(csv, mapping), token),
            token);

        second.Should().Be(first);
        await CrmImportApi.WaitForCompletedAsync(admin, Kind, first, token);
        var count = await ReadAsync(owner.OrganizationId, db => db.CrmImports
            .IgnoreQueryFilters()
            .CountAsync(import => import.OrganizationId == owner.OrganizationId, token));
        count.Should().Be(1);
    }

    [Fact]
    public async Task Start_WhenEnqueueFails_MarksImportFailedRemovesSourceAndReturnsStableError()
    {
        var token = TestContext.Current.CancellationToken;
        using var failingFactory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraServices: services =>
            {
                services.RemoveAll<IBackgroundJobClient>();
                services.AddSingleton<IBackgroundJobClient>(provider => new CrmImportEnqueueFailingJobClient(
                    new BackgroundJobClient(provider.GetRequiredService<JobStorage>())));
            });
        var owner = await IdentitySetup.CreateOwnerAsync(failingFactory, mailpit, token);
        using var admin = CrmApi.Client(failingFactory, owner.AccessToken);
        var csv = "first_name,email\nOlena,olena@example.test";
        var mapping = new Dictionary<string, string> { ["first_name"] = "first_name", ["email"] = "email" };

        var response = await CrmImportApi.StartAsync(admin, Kind, null, CrmImportApi.Body(csv, mapping), token);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await CrmApi.ErrorCodeAsync(response, token)).Should().Be(CrmErrorCodes.ImportEnqueueFailed);
        using var scope = failingFactory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(owner.OrganizationId);
        try
        {
            var row = await db.CrmImports.IgnoreQueryFilters()
                .SingleAsync(import => import.OrganizationId == owner.OrganizationId, token);
            row.Status.Should().Be(CrmImportStatuses.Failed);
            row.ErrorCode.Should().Be(CrmErrorCodes.ImportEnqueueFailed);
            var storage = scope.ServiceProvider.GetRequiredService<CrmImportStorage>();
            File.Exists(storage.PathFor(row.SourceFileName)).Should().BeFalse();
        }
        finally
        {
            tenant.Clear();
        }
    }

    [Fact]
    public async Task ImportData_IsIsolatedBetweenTenants()
    {
        var token = TestContext.Current.CancellationToken;
        var ownerA = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var adminA = CrmApi.Client(_factory, ownerA.AccessToken);
        await CrmApi.CreateContactAsync(
            adminA,
            ContactFaker.Create() with { Email = "shared@example.test" },
            token);
        var csv = "first_name,email\nOlena,olena@example.test";
        var mapping = new Dictionary<string, string> { ["first_name"] = "first_name", ["email"] = "email" };
        var importA = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(adminA, Kind, null, CrmImportApi.Body(csv, mapping), token),
            token);
        await CrmImportApi.WaitForCompletedAsync(adminA, Kind, importA, token);

        var ownerB = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var adminB = CrmApi.Client(_factory, ownerB.AccessToken);
        var previewB = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(
                adminB,
                Kind,
                CrmImportApi.Body("first_name,email\nOther,shared@example.test", mapping),
                token),
            token);
        previewB.GetProperty("createRows").GetInt32().Should().Be(1);
        previewB.GetProperty("duplicateRows").GetInt32().Should().Be(0);

        var getB = await adminB.GetAsync(CrmImportApi.ImportRoute(Kind, importA), token);
        getB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(getB, token)).Should().Be(CrmErrorCodes.ImportNotFound);
        var downloadB = await CrmImportApi.DownloadErrorsAsync(adminB, Kind, importA, token);
        downloadB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(downloadB, token)).Should().Be(CrmErrorCodes.ImportNotFound);
    }

    [Fact]
    public async Task OutOfScopeContact_CannotBeOverwritten_AndImportIsVisibleOnlyToRequester()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var repA = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var repB = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var otherAdmin = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.AdminRoleId, token);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(
            admin,
            ContactFaker.CreateOwnedBy(repB.UserId) with { FirstName = "OwnedByB", Email = "repb@example.test" },
            token));
        using var repAClient = CrmApi.Client(_factory, repA.AccessToken);
        var csv = "first_name,last_name,email\nChanged,Name,repb@example.test";
        var mapping = new Dictionary<string, string>
        {
            ["first_name"] = "first_name",
            ["last_name"] = "last_name",
            ["email"] = "email",
        };
        var body = CrmImportApi.Body(csv, mapping, duplicateMode: "update");

        var preview = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(repAClient, Kind, body, token),
            token);
        preview.GetProperty("invalidRows").GetInt32().Should().Be(1);
        preview.GetProperty("updateRows").GetInt32().Should().Be(0);
        preview.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportContactOutOfScope);

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(repAClient, Kind, null, body, token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(repAClient, Kind, importId, token);
        completed.GetProperty("failedRows").GetInt32().Should().Be(1);
        completed.GetProperty("updatedRows").GetInt32().Should().Be(0);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeTrue();
        var contact = await ReadContactAsync(owner.OrganizationId, contactId, token);
        contact.FirstName.Should().Be("OwnedByB");

        var download = await CrmImportApi.DownloadErrorsAsync(repAClient, Kind, importId, token);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        var csvReport = await download.Content.ReadAsStringAsync(token);
        csvReport.Should().Contain(CrmErrorCodes.ImportContactOutOfScope);

        using var adminClient = CrmApi.Client(_factory, otherAdmin.AccessToken);
        var getOther = await adminClient.GetAsync(CrmImportApi.ImportRoute(Kind, importId), token);
        getOther.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(getOther, token)).Should().Be(CrmErrorCodes.ImportNotFound);
        var downloadOther = await CrmImportApi.DownloadErrorsAsync(adminClient, Kind, importId, token);
        downloadOther.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(downloadOther, token)).Should().Be(CrmErrorCodes.ImportNotFound);
    }

    [Fact]
    public async Task ErrorReport_DownloadIsFormulaSafe_AndCleanupRemovesFilesAndRowAfterExpiry()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var csv = "first_name,email\nFormula,=cmd|' /C calc'!A0";
        var mapping = new Dictionary<string, string> { ["first_name"] = "first_name", ["email"] = "email" };

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, CrmImportApi.Body(csv, mapping), token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(admin, Kind, importId, token);
        completed.GetProperty("failedRows").GetInt32().Should().Be(1);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeTrue();

        var download = await CrmImportApi.DownloadErrorsAsync(admin, Kind, importId, token);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        download.Content.Headers.ContentType.CharSet.Should().Be("utf-8");
        var bytes = await download.Content.ReadAsByteArrayAsync(token);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var csvReport = await download.Content.ReadAsStringAsync(token);
        csvReport.Should().Contain("row_number,field,error_code,message,raw_identifier");
        csvReport.Should().Contain(CrmErrorCodes.ImportEmailInvalid);
        csvReport.Should().Contain("'=cmd|");
        csvReport.Should().NotContain(",=cmd|");

        var paths = await ReadAsync(owner.OrganizationId, db => db.CrmImports
            .IgnoreQueryFilters()
            .Where(import => import.Id == importId)
            .Select(import => new { import.SourceFileName, import.ErrorReportFileName })
            .SingleAsync(token));
        paths.ErrorReportFileName.Should().NotBeNull();
        using (var scope = _factory.Services.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<CrmImportStorage>();
            File.Exists(storage.PathFor(paths.SourceFileName)).Should().BeTrue();
            File.Exists(storage.PathFor(paths.ErrorReportFileName!)).Should().BeTrue();
        }

        _factory.Clock.Advance(BeyondExpiry);
        var expired = await CrmImportApi.DownloadErrorsAsync(admin, Kind, importId, token);
        expired.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(expired, token)).Should().Be(CrmErrorCodes.ImportExpired);

        using var cleanupScope = _factory.Services.CreateScope();
        var cleanup = ActivatorUtilities.CreateInstance<CrmImportCleanupJob>(cleanupScope.ServiceProvider);
        await cleanup.ExecuteAsync(null, token);
        var cleanupStorage = cleanupScope.ServiceProvider.GetRequiredService<CrmImportStorage>();
        File.Exists(cleanupStorage.PathFor(paths.SourceFileName)).Should().BeFalse();
        File.Exists(cleanupStorage.PathFor(paths.ErrorReportFileName!)).Should().BeFalse();
        var remaining = await ReadAsync(owner.OrganizationId, db => db.CrmImports
            .IgnoreQueryFilters()
            .CountAsync(import => import.OrganizationId == owner.OrganizationId, token));
        remaining.Should().Be(0);
    }

    private static async Task CreateContactCustomFieldAsync(
        HttpClient admin,
        string key,
        string fieldType,
        CancellationToken cancellationToken)
    {
        var response = await admin.PostAsJsonAsync(
            CrmRoutes.CustomFields,
            new { entityType = "contact", key, label = key, fieldType, options = (string[]?)null, isRequired = false, position = 0 },
            cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<Contact> ReadContactAsync(Guid organizationId, Guid contactId, CancellationToken cancellationToken) =>
        await ReadAsync(organizationId, db => db.Contacts
            .IgnoreQueryFilters()
            .SingleAsync(contact => contact.Id == contactId, cancellationToken));

    private async Task<T> ReadAsync<T>(Guid organizationId, Func<CrmDbContext, Task<T>> read)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await read(db);
        }
        finally
        {
            tenant.Clear();
        }
    }
}
