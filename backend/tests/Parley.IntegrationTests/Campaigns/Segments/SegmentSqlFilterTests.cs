using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parley.Api;
using Parley.Api.Controllers.Campaigns;
using Parley.Api.Controllers.Crm;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Crm.Persistence;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Segments;

/// <summary>
/// Segments are evaluated by SQL-compiled audience filters: nested AND/OR groups, uplift/CLV segments, custom fields,
/// deal stages and tenant isolation all go through the same compiled predicate as the campaign freeze.
/// </summary>
public sealed class SegmentSqlFilterTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string CountProperty = "count";

    private const string SampleProperty = "sample";

    private const string IdProperty = "id";

    private const string VersionProperty = "version";

    private const int RecentOrderDays = 10;

    private const int DistantOrderDays = 100;

    private const int WindowDays = 30;

    private const short TagColorIndex = 1;

    private const int HoldoutShareBps = 5000;

    private const string DefaultCurrency = "UAH";

    private const string NoteField = "note";

    private const string ScoreField = "score";

    private const string DateField = "joined_on";

    private const string BooleanField = "is_vip";

    private const string TierField = "tier";

    private static readonly string UpdateLastOrderSql =
        $"UPDATE \"{CrmSchemaNames.Schema}\".\"{CrmSchemaNames.ContactsTable}\" SET last_order_at = @at WHERE id = @id";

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
    public async Task Preview_AndOrNestedGroups_CombinesCountryTagAndRecency()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var vip = await CreateTagAsync(admin, "vip", token);
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        var anna = await CreateContactAsync(admin, "anna@andor.example.test", "DE", null, token);
        var bo = await CreateContactAsync(admin, "bo@andor.example.test", "DE", null, token);
        var chloe = await CreateContactAsync(admin, "chloe@andor.example.test", "FR", null, token);
        var dan = await CreateContactAsync(admin, "dan@andor.example.test", "FR", null, token);
        var eve = await CreateContactAsync(admin, "eve@andor.example.test", "DE", null, token);
        await AttachTagsAsync(admin, anna, [vip], token);
        await AttachTagsAsync(admin, eve, [vip], token);
        await SetLastOrderAsync(anna, now.AddDays(-RecentOrderDays), token);
        await SetLastOrderAsync(bo, now, token);
        await SetLastOrderAsync(chloe, now.AddDays(-RecentOrderDays), token);
        await SetLastOrderAsync(dan, now.AddDays(-DistantOrderDays), token);
        await SetLastOrderAsync(eve, now.AddDays(-DistantOrderDays), token);

        var view = await PreviewAsync(
            admin,
            new
            {
                match = "any",
                groups = new object[]
                {
                    new { match = "all", countryCodes = new[] { "DE" }, tagIds = new[] { vip } },
                    new { match = "all", countryCodes = new[] { "FR" }, daysSinceLastOrder = WindowDays },
                },
            },
            token);

        view.GetProperty(CountProperty).GetInt32().Should().Be(3, "the AND group selects Anna and Eve, the other branch selects Chloe");
        view.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().BeEquivalentTo([anna, chloe, eve]);
    }

    [Fact]
    public async Task Preview_UpliftSegmentFilter_IsRefusedWithoutScoresAndFiltersWithScores()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var persuadable = await CreateContactAsync(admin, "uplift1@uplift.example.test", "DE", null, token);
        var doNotDisturb = await CreateContactAsync(admin, "uplift2@uplift.example.test", "DE", null, token);
        var body = new { upliftSegments = new[] { UpliftSegmentNames.Persuadable } };

        await PreviewErrorAsync(admin, body, CampaignsErrorCodes.SegmentUpliftNotAvailable, token);

        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal> { [persuadable] = 0.2m, [doNotDisturb] = 0.1m },
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>(),
            upliftSegments: new Dictionary<Guid, string>
            {
                [persuadable] = UpliftSegmentNames.Persuadable,
                [doNotDisturb] = UpliftSegmentNames.DoNotDisturb,
            },
            cancellationToken: token);

        var persuadableView = await PreviewAsync(admin, body, token);
        persuadableView.GetProperty(CountProperty).GetInt32().Should().Be(1);
        persuadableView.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(persuadable);

        var dndView = await PreviewAsync(admin, new { upliftSegments = new[] { UpliftSegmentNames.DoNotDisturb } }, token);
        dndView.GetProperty(CountProperty).GetInt32().Should().Be(1);
        dndView.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(doNotDisturb);
    }

    [Fact]
    public async Task Preview_ClvSegmentInsideOrGroup_CombinesWithCrmFilter()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var highValue = await CreateContactAsync(admin, "clv1@clvor.example.test", "DE", null, token);
        var lowValue = await CreateContactAsync(admin, "clv2@clvor.example.test", "DE", null, token);
        await CreateContactAsync(admin, "clv3@clvor.example.test", "DE", null, token);
        var french = await CreateContactAsync(admin, "clv4@clvor.example.test", "FR", null, token);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>
            {
                [highValue] = (300m, 0.9m),
                [lowValue] = (50m, 0.9m),
            },
            clvSegments: new Dictionary<Guid, string>
            {
                [highValue] = ClvSegmentNames.HighValueActive,
                [lowValue] = ClvSegmentNames.LowValueActive,
            },
            cancellationToken: token);

        var view = await PreviewAsync(
            admin,
            new
            {
                match = "any",
                groups = new object[]
                {
                    new { countryCodes = new[] { "FR" } },
                    new { clvSegments = new[] { ClvSegmentNames.HighValueActive } },
                },
            },
            token);

        view.GetProperty(CountProperty).GetInt32().Should().Be(2, "the OR group selects the French contact and the high-value CLV member");
        view.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().BeEquivalentTo([highValue, french]);
    }

    [Fact]
    public async Task Preview_CustomFieldFilters_WorkAcrossAllTypesAndRejectInvalidDefinitions()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await CreateDefinitionAsync(admin, NoteField, "text", null, token);
        await CreateDefinitionAsync(admin, ScoreField, "number", null, token);
        await CreateDefinitionAsync(admin, DateField, "date", null, token);
        await CreateDefinitionAsync(admin, BooleanField, "boolean", null, token);
        await CreateDefinitionAsync(admin, TierField, "select", ["gold", "silver"], token);
        await CreateContactAsync(
            admin,
            "cf1@custom.example.test",
            "DE",
            new Dictionary<string, JsonElement>
            {
                [NoteField] = JsonSerializer.SerializeToElement("vip customer"),
                [ScoreField] = JsonSerializer.SerializeToElement(100),
                [DateField] = JsonSerializer.SerializeToElement("2026-01-15"),
                [BooleanField] = JsonSerializer.SerializeToElement(true),
                [TierField] = JsonSerializer.SerializeToElement("gold"),
            },
            token);
        await CreateContactAsync(
            admin,
            "cf2@custom.example.test",
            "DE",
            new Dictionary<string, JsonElement>
            {
                [NoteField] = JsonSerializer.SerializeToElement("regular"),
                [ScoreField] = JsonSerializer.SerializeToElement(50),
                [DateField] = JsonSerializer.SerializeToElement("2025-06-01"),
                [BooleanField] = JsonSerializer.SerializeToElement(false),
                [TierField] = JsonSerializer.SerializeToElement("silver"),
            },
            token);
        var sparse = await CreateContactAsync(
            admin,
            "cf3@custom.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);

        await AssertPreviewCountAsync(admin, CustomField("note", "eq", "vip customer"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField("note", "neq", "regular"), 2, token);
        await AssertPreviewCountAsync(admin, CustomField("note", "contains", "vip"), 2, token);
        await AssertPreviewCountAsync(admin, CustomField(ScoreField, "gte", "60"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(ScoreField, "lt", "60"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(ScoreField, "eq", "50"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(DateField, "gte", "2026-01-01"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(BooleanField, "eq", "true"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(TierField, "eq", "gold"), 1, token);
        await AssertPreviewCountAsync(admin, CustomField(TierField, "neq", "gold"), 2, token);
        await AssertPreviewCountAsync(admin, CustomField(TierField, "is_set"), 2, token);
        await AssertPreviewCountAsync(admin, CustomField(TierField, "is_not_set"), 1, token);
        var sparsePreview = await PreviewAsync(admin, new { customFields = new[] { CustomField(TierField, "is_not_set") } }, token);
        sparsePreview.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(sparse);

        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField("unknown_field", "eq", "x") } }, CampaignsErrorCodes.SegmentCustomFieldInvalid, token);
        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField(NoteField, "gt", "x") } }, CampaignsErrorCodes.SegmentCustomFieldOperatorInvalid, token);
        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField(ScoreField, "gte", "abc") } }, CampaignsErrorCodes.SegmentCustomFieldValueInvalid, token);
        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField(DateField, "gte", "18/12/2026") } }, CampaignsErrorCodes.SegmentCustomFieldValueInvalid, token);
        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField(BooleanField, "eq", "yes") } }, CampaignsErrorCodes.SegmentCustomFieldValueInvalid, token);
        await PreviewErrorAsync(admin, new { customFields = new[] { CustomField(TierField, "eq", "bronze") } }, CampaignsErrorCodes.SegmentCustomFieldValueInvalid, token);

        var archivedFieldId = await CreateDefinitionAsync(admin, "archived_field", "text", null, token);
        var archived = await admin.PostAsync(IdentityApi.Route(CrmRoutes.CustomFieldArchive, archivedFieldId), null, token);
        archived.StatusCode.Should().Be(HttpStatusCode.OK);
        var archivedPreview = await PreviewAsync(admin, new { customFields = new[] { CustomField("archived_field", "eq", "x") } }, token);
        archivedPreview.GetProperty(CountProperty).GetInt32().Should().Be(0);
        var rejectedCreate = await admin.PostAsJsonAsync(
            CampaignsRoutes.Segments,
            new { name = "Archived field", definition = new { customFields = new[] { CustomField("archived_field", "eq", "x") } } },
            token);
        rejectedCreate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(rejectedCreate, token)).Should().Be(CampaignsErrorCodes.SegmentCustomFieldInvalid);

        var created = await admin.PostAsJsonAsync(
            CampaignsRoutes.Segments,
            new { name = "Custom", definition = new { customFields = new[] { CustomField(NoteField, "eq", "vip customer") } } },
            token);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdJson = await AuthTestClient.ReadJsonAsync(created, token);
        var segmentId = createdJson.GetProperty(IdProperty).GetGuid();
        var updated = await admin.PutAsJsonAsync(
            IdentityApi.Route(CampaignsRoutes.SegmentById, segmentId),
            new
            {
                name = "Custom updated",
                definition = new { customFields = new[] { CustomField(ScoreField, "gte", "60") } },
                version = createdJson.GetProperty(VersionProperty).GetUInt32(),
            },
            token);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Preview_InvalidDefinitionShapes_Return400WithFieldErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);

        var emptyGroup = await admin.PostAsJsonAsync(
            CampaignsRoutes.SegmentPreview,
            new { groups = new[] { new { } } },
            token);
        await AssertValidationFieldErrorAsync(
            emptyGroup,
            "Definition.Groups[0]",
            CampaignsErrorCodes.SegmentGroupEmpty,
            token);

        var unknownMatch = await admin.PostAsJsonAsync(
            CampaignsRoutes.SegmentPreview,
            new { match = "xor" },
            token);
        await AssertValidationFieldErrorAsync(
            unknownMatch,
            "Definition.Match",
            ErrorCodes.ValidationFailed,
            token);
    }

    [Fact]
    public async Task Preview_DealStageFilter_MatchesOnlyLiveDealInStage()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var stages = await DefaultStagesAsync(admin, token);
        var targetStage = stages[0].Id;
        var otherStage = stages[1].Id;
        var live = await CreateContactAsync(admin, "deal1@deal.example.test", "DE", null, token);
        var other = await CreateContactAsync(admin, "deal2@deal.example.test", "DE", null, token);
        var deleted = await CreateContactAsync(admin, "deal3@deal.example.test", "DE", null, token);
        await CreateContactAsync(admin, "deal4@deal.example.test", "DE", null, token);
        await CreateDealAsync(admin, "Live", live, targetStage, token);
        await CreateDealAsync(admin, "Other", other, otherStage, token);
        var removedDeal = await CreateDealAsync(admin, "Removed", deleted, targetStage, token);
        var delete = await admin.DeleteAsync(IdentityApi.Route(CrmRoutes.DealById, removedDeal), token);
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var view = await PreviewAsync(admin, new { dealStageIds = new[] { targetStage } }, token);

        view.GetProperty(CountProperty).GetInt32().Should().Be(1);
        view.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(live);
    }

    [Fact]
    public async Task Prepare_ComplexSegment_FreezesOnlyContactsMatchingAllCriteria()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        await CreateDefinitionAsync(admin, NoteField, "text", null, token);
        var stages = await DefaultStagesAsync(admin, token);
        var targetStage = stages[0].Id;
        var matching = await CreateContactAsync(
            admin,
            "freeze1@freeze.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);
        var wrongNote = await CreateContactAsync(
            admin,
            "freeze2@freeze.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("regular") },
            token);
        var noDeal = await CreateContactAsync(
            admin,
            "freeze3@freeze.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);
        var dnd = await CreateContactAsync(
            admin,
            "freeze4@freeze.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);
        await CreateDealAsync(admin, "Match", matching, targetStage, token);
        await CreateDealAsync(admin, "Wrong note", wrongNote, targetStage, token);
        await CreateDealAsync(admin, "Dnd", dnd, targetStage, token);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>
            {
                [matching] = 0.2m,
                [wrongNote] = 0.2m,
                [noDeal] = 0.2m,
                [dnd] = 0.1m,
            },
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>(),
            upliftSegments: new Dictionary<Guid, string>
            {
                [matching] = UpliftSegmentNames.Persuadable,
                [wrongNote] = UpliftSegmentNames.Persuadable,
                [noDeal] = UpliftSegmentNames.Persuadable,
                [dnd] = UpliftSegmentNames.DoNotDisturb,
            },
            cancellationToken: token);
        var segment = await admin.PostAsJsonAsync(
            CampaignsRoutes.Segments,
            new
            {
                name = "Complex",
                definition = new
                {
                    match = "all",
                    dealStageIds = new[] { targetStage },
                    upliftSegments = new[] { UpliftSegmentNames.Persuadable },
                    customFields = new[] { CustomField(NoteField, "eq", "vip") },
                },
            },
            token);
        segment.StatusCode.Should().Be(HttpStatusCode.Created);
        var segmentId = (await AuthTestClient.ReadJsonAsync(segment, token)).GetProperty(IdProperty).GetGuid();
        var campaign = await admin.PostAsJsonAsync(
            CampaignsRoutes.Campaigns,
            new
            {
                name = "Complex audience",
                templateId,
                segmentId,
                holdoutShareBps = HoldoutShareBps,
                targetingMode = CampaignTargetingModes.All,
            },
            token);
        campaign.StatusCode.Should().Be(HttpStatusCode.Created);
        var campaignId = (await AuthTestClient.ReadJsonAsync(campaign, token)).GetProperty(IdProperty).GetGuid();

        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token);

        var recipients = await ReadRecipientContactIdsAsync(campaignId, token);
        recipients.Should().Equal(matching);
    }

    [Fact]
    public async Task Preview_TenantIsolation_ForeignContactsDealsTagsAndScoresNeverMatch()
    {
        var token = TestContext.Current.CancellationToken;
        var firstOwner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var secondOwner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var firstAdmin = CrmApi.Client(_factory, firstOwner.AccessToken);
        using var secondAdmin = CrmApi.Client(_factory, secondOwner.AccessToken);
        var firstTag = await CreateTagAsync(firstAdmin, "vip", token);
        var secondTag = await CreateTagAsync(secondAdmin, "vip", token);
        await CreateDefinitionAsync(firstAdmin, NoteField, "text", null, token);
        await CreateDefinitionAsync(secondAdmin, NoteField, "text", null, token);
        var firstStages = await DefaultStagesAsync(firstAdmin, token);
        var secondStages = await DefaultStagesAsync(secondAdmin, token);
        var firstContact = await CreateContactAsync(
            firstAdmin,
            "iso1@tenant.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);
        var secondContact = await CreateContactAsync(
            secondAdmin,
            "iso2@tenant.example.test",
            "DE",
            new Dictionary<string, JsonElement> { [NoteField] = JsonSerializer.SerializeToElement("vip") },
            token);
        await AttachTagsAsync(firstAdmin, firstContact, [firstTag], token);
        await AttachTagsAsync(secondAdmin, secondContact, [secondTag], token);
        await CreateDealAsync(firstAdmin, "First", firstContact, firstStages[0].Id, token);
        await CreateDealAsync(secondAdmin, "Second", secondContact, secondStages[0].Id, token);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            firstOwner.OrganizationId,
            new Dictionary<Guid, decimal> { [firstContact] = 0.2m },
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>(),
            upliftSegments: new Dictionary<Guid, string> { [firstContact] = UpliftSegmentNames.Persuadable },
            cancellationToken: token);
        await SeedUpliftScoresAsync(
            secondOwner.OrganizationId,
            "crm_uplift-tenant-isolated",
            new Dictionary<Guid, string> { [secondContact] = UpliftSegmentNames.Persuadable },
            token);

        var firstView = await PreviewAsync(
            firstAdmin,
            new
            {
                countryCodes = new[] { "DE" },
                tagIds = new[] { firstTag },
                dealStageIds = new[] { firstStages[0].Id },
                customFields = new[] { CustomField(NoteField, "eq", "vip") },
                upliftSegments = new[] { UpliftSegmentNames.Persuadable },
            },
            token);
        var secondView = await PreviewAsync(
            secondAdmin,
            new
            {
                countryCodes = new[] { "DE" },
                tagIds = new[] { secondTag },
                dealStageIds = new[] { secondStages[0].Id },
                customFields = new[] { CustomField(NoteField, "eq", "vip") },
                upliftSegments = new[] { UpliftSegmentNames.Persuadable },
            },
            token);

        firstView.GetProperty(CountProperty).GetInt32().Should().Be(1);
        firstView.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(firstContact);
        secondView.GetProperty(CountProperty).GetInt32().Should().Be(1);
        secondView.GetProperty(SampleProperty).EnumerateArray().Select(id => id.GetGuid()).Should().Equal(secondContact);
    }

    private static object CustomField(string key, string operation, string? value = null) =>
        new Dictionary<string, object?> { ["key"] = key, ["operator"] = operation, ["value"] = value };

    private static async Task<JsonElement> PreviewAsync(HttpClient admin, object body, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(CampaignsRoutes.SegmentPreview, body, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, token);
    }

    private static async Task PreviewErrorAsync(HttpClient admin, object body, string code, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(CampaignsRoutes.SegmentPreview, body, token);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(response, token)).Should().Be(code);
    }

    private static async Task AssertValidationFieldErrorAsync(
        HttpResponseMessage response,
        string field,
        string fieldCode,
        CancellationToken token)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await AuthTestClient.ReadJsonAsync(response, token);
        problem.GetProperty(ApiConstants.ProblemCode).GetString().Should().Be(ErrorCodes.ValidationFailed);
        var errors = problem.GetProperty(ApiConstants.ProblemErrors);
        errors.GetProperty(field)[0].GetProperty(ApiConstants.ProblemFieldCode).GetString().Should().Be(fieldCode);
    }

    private static async Task AssertPreviewCountAsync(HttpClient admin, object filter, int expectedCount, CancellationToken token)
    {
        var view = await PreviewAsync(admin, new { customFields = new[] { filter } }, token);
        view.GetProperty(CountProperty).GetInt32().Should().Be(expectedCount);
    }

    private static async Task<Guid> CreateTagAsync(HttpClient admin, string name, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(CrmRoutes.Tags, new { name, colorIndex = TagColorIndex }, token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task AttachTagsAsync(HttpClient admin, Guid contactId, Guid[] tagIds, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(IdentityApi.Route(CrmRoutes.ContactTags, contactId), new { tagIds }, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<Guid> CreateDefinitionAsync(
        HttpClient admin,
        string key,
        string fieldType,
        IReadOnlyList<string>? options,
        CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            CrmRoutes.CustomFields,
            new { entityType = "contact", key, label = key, fieldType, options, isRequired = false, position = 0 },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task<Guid> CreateContactAsync(
        HttpClient admin,
        string email,
        string country,
        IReadOnlyDictionary<string, JsonElement>? customFields,
        CancellationToken token)
    {
        var body = new ContactBody("Test", "Contact", email, null, null, country, null, null, null, customFields);
        return CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, body, token));
    }

    private static async Task<IReadOnlyList<PipelineApi.Stage>> DefaultStagesAsync(HttpClient admin, CancellationToken token)
    {
        var pipelineId = await PipelineApi.DefaultPipelineIdAsync(admin, token);
        return await PipelineApi.StagesAsync(admin, pipelineId, token);
    }

    private static async Task<Guid> CreateDealAsync(
        HttpClient admin,
        string title,
        Guid contactId,
        Guid stageId,
        CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            CrmRoutes.Deals,
            new { title, amount = 100m, currency = DefaultCurrency, contactId, stageId },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private async Task SetLastOrderAsync(Guid contactId, DateTime lastOrderAt, CancellationToken token)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand(UpdateLastOrderSql, connection);
        command.Parameters.AddWithValue("at", lastOrderAt);
        command.Parameters.AddWithValue("id", contactId);
        (await command.ExecuteNonQueryAsync(token)).Should().Be(1);
    }

    private async Task<List<Guid>> ReadRecipientContactIdsAsync(Guid campaignId, CancellationToken token)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand(
            "SELECT contact_id FROM campaigns.recipients WHERE campaign_id = @campaign ORDER BY contact_id",
            connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        await using var reader = await command.ExecuteReaderAsync(token);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(token))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private async Task SeedUpliftScoresAsync(
        Guid organizationId,
        string modelVersion,
        IReadOnlyDictionary<Guid, string> segments,
        CancellationToken token)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(organizationId);
        var dbContext = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        dbContext.ModelVersions.Add(new ModelVersion
        {
            ModelName = ScoringModelNames.Uplift,
            Version = modelVersion,
            Kind = ScoreKinds.Uplift,
            FeatureSchemaVersion = InsightsSeed.FeatureSchemaVersion,
            Provenance = ScoringProvenances.SemiSynthetic,
            TrainedAt = now.AddDays(-1),
            Metrics = "{}",
            IsServiceDefault = false,
            IsAvailable = true,
            SyncedAt = now,
        });
        var setting = await dbContext.MlSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(row => row.OrganizationId == organizationId, token);
        if (setting is null)
        {
            setting = new MlSetting { OrganizationId = organizationId };
            dbContext.MlSettings.Add(setting);
        }

        setting.MlEnabled = true;
        setting.ActiveUpliftVersion = modelVersion;
        var run = new ScoringRun
        {
            OrganizationId = organizationId,
            Kind = ScoreKinds.Uplift,
            ModelName = ScoringModelNames.Uplift,
            ModelVersion = modelVersion,
            FeatureSchemaVersion = InsightsSeed.FeatureSchemaVersion,
            Status = ScoringRunStatuses.Completed,
            ContactsTotal = segments.Count,
            ContactsScored = segments.Count,
            StartedAt = now.AddMinutes(-1),
            FinishedAt = now,
        };
        dbContext.ScoringRuns.Add(run);
        foreach (var (contactId, segment) in segments)
        {
            dbContext.Scores.Add(new Score
            {
                OrganizationId = organizationId,
                ScoringRunId = run.Id,
                ContactId = contactId,
                ScoreKind = ScoreKinds.Uplift,
                ModelName = ScoringModelNames.Uplift,
                ModelVersion = modelVersion,
                FeatureSchemaVersion = InsightsSeed.FeatureSchemaVersion,
                Value = 0.2m,
                Payload = JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    [ScorePayloadKeys.Segment] = segment,
                    [ScorePayloadKeys.PTreated] = 0.3m,
                    [ScorePayloadKeys.PControl] = 0.1m,
                }),
                ScoredAt = now,
            });
        }

        await dbContext.SaveChangesAsync(token);
    }
}
