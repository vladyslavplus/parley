using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Crm;
using Parley.Api.Controllers.Insights;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Domain.Organizations;
using Parley.Insights.Contracts.Clv;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Contacts;

/// <summary>
/// The CLV segment filter of the contact list, the scoped member bound, and the ML visibility matrix on the contact
/// view: the segment badge is visible to every reader, the CLV value and currency only with the ML view permission.
/// </summary>
public sealed class ContactClvFilterTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ItemsProperty = "items";

    private const string ClvSegmentProperty = "clvSegment";

    private const string ClvValueProperty = "clvValue";

    private const string ClvCurrencyProperty = "clvCurrency";

    private const string IdProperty = "id";

    private const string VersionProperty = "version";

    private const string DefaultCountry = "DE";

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
    public async Task ContactList_ClvSegmentFilter_ReturnsScopedMembersWithSegmentsAndGatedClvNumbers()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);
        var representative = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);

        var atRiskOwned = await CreateContactAsync(admin, "AtRiskOwned", representative.UserId, token);
        var activeOwned = await CreateContactAsync(admin, "ActiveOwned", representative.UserId, token);
        var highActive = await CreateContactAsync(admin, "HighActive", null, token);
        var lowAtRisk = await CreateContactAsync(admin, "LowAtRisk", null, token);

        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>
            {
                [atRiskOwned] = (100m, 0.2m),
                [activeOwned] = (80m, 0.8m),
                [highActive] = (300m, 0.9m),
                [lowAtRisk] = (50m, 0.1m),
            },
            cancellationToken: token);
        var day = DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime);
        await InsightsSeed.SeedRfmDayAsync(
            _factory,
            owner.OrganizationId,
            day,
            new Dictionary<Guid, Guid?>
            {
                [atRiskOwned] = representative.UserId,
                [activeOwned] = representative.UserId,
                [highActive] = null,
                [lowAtRisk] = null,
            },
            token);

        var adminResponse = await admin.GetAsync($"{CrmRoutes.Contacts}?clvSegment={ClvSegmentNames.HighValueAtRisk}", token);
        adminResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminItem = (await AuthTestClient.ReadJsonAsync(adminResponse, token))
            .GetProperty(ItemsProperty).EnumerateArray().Single();
        adminItem.GetProperty(IdProperty).GetGuid().Should().Be(atRiskOwned);
        adminItem.GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueAtRisk);
        adminItem.GetProperty(ClvValueProperty).GetDecimal().Should().Be(100m);
        adminItem.GetProperty(ClvCurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);

        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);
        var marketerResponse = await marketerClient.GetAsync($"{CrmRoutes.Contacts}?clvSegment={ClvSegmentNames.HighValueAtRisk}", token);
        marketerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var marketerItem = (await AuthTestClient.ReadJsonAsync(marketerResponse, token))
            .GetProperty(ItemsProperty).EnumerateArray().Single();
        marketerItem.GetProperty(IdProperty).GetGuid().Should().Be(atRiskOwned);
        marketerItem.GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueAtRisk);
        marketerItem.GetProperty(ClvValueProperty).GetDecimal().Should().Be(100m);
        marketerItem.GetProperty(ClvCurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);

        using var representativeClient = CrmApi.Client(_factory, representative.AccessToken);
        var representativeResponse = await representativeClient.GetAsync(
            $"{CrmRoutes.Contacts}?clvSegment={ClvSegmentNames.HighValueAtRisk}",
            token);
        representativeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var representativeItems = (await AuthTestClient.ReadJsonAsync(representativeResponse, token))
            .GetProperty(ItemsProperty).EnumerateArray().ToList();
        representativeItems.Select(item => item.GetProperty(IdProperty).GetGuid()).Should().Equal([atRiskOwned]);
        var representativeItem = representativeItems.Single();
        representativeItem.GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueAtRisk);
        representativeItem.GetProperty(ClvValueProperty).ValueKind.Should().Be(JsonValueKind.Null);
        representativeItem.GetProperty(ClvCurrencyProperty).ValueKind.Should().Be(JsonValueKind.Null);

        var allRepresentative = await AuthTestClient.ReadJsonAsync(
            await representativeClient.GetAsync($"{CrmRoutes.Contacts}?limit=20", token),
            token);
        var allItems = allRepresentative.GetProperty(ItemsProperty).EnumerateArray().ToList();
        allItems.Should().HaveCount(2);
        allItems.Single(item => item.GetProperty(IdProperty).GetGuid() == activeOwned)
            .GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.LowValueActive);
        allItems.Should().OnlyContain(item =>
            item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(ClvCurrencyProperty).ValueKind == JsonValueKind.Null);

        var invalid = await admin.GetAsync($"{CrmRoutes.Contacts}?clvSegment=champions", token);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.FieldErrorCodeAsync(invalid, "clvSegment", token)).Should().Be(ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task ContactList_ClvSegmentAndValue_DisappearWhenMlIsSwitchedOff()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var active = await CreateContactAsync(admin, "MlOffActive", null, token);
        var atRisk = await CreateContactAsync(admin, "MlOffAtRisk", null, token);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>
            {
                [active] = (300m, 0.9m),
                [atRisk] = (100m, 0.2m),
            },
            clvSegments: new Dictionary<Guid, string>
            {
                [active] = ClvSegmentNames.HighValueActive,
                [atRisk] = ClvSegmentNames.HighValueAtRisk,
            },
            cancellationToken: token);
        var settings = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.MlSettings, token), token);
        var version = settings.GetProperty(VersionProperty).GetUInt32();
        (await admin.PutAsJsonAsync(InsightsRoutes.MlSettings, new { mlEnabled = false, version }, token)).EnsureSuccessStatusCode();

        var list = await AuthTestClient.ReadJsonAsync(await admin.GetAsync($"{CrmRoutes.Contacts}?limit=20", token), token);
        var items = list.GetProperty(ItemsProperty).EnumerateArray().ToList();
        items.Should().HaveCount(2);
        items.Should().OnlyContain(item =>
            item.GetProperty(ClvSegmentProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Null);

        var filtered = await admin.GetAsync($"{CrmRoutes.Contacts}?clvSegment={ClvSegmentNames.HighValueActive}", token);
        filtered.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(filtered, token)).GetProperty(ItemsProperty).EnumerateArray().Should().BeEmpty();
    }

    [Fact]
    public async Task ClvMemberIds_StampedRun_TruncatesAtMaximum_AndReportsACountPastIt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contacts = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            contacts.Add(await CreateContactAsync(admin, $"Stamped{index}", null, token));
        }

        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            contacts.ToDictionary(contactId => contactId, _ => (Clv: 100m, PAlive: 0.9m)),
            clvSegments: contacts.ToDictionary(contactId => contactId, _ => ClvSegmentNames.HighValueActive),
            cancellationToken: token);

        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(owner.OrganizationId);
        var reader = scope.ServiceProvider.GetRequiredService<IClvSegmentReader>();
        var truncated = await reader.ReadMemberIdsAsync(ClvSegmentNames.HighValueActive, maximum: 2, visibleOwnerUserIds: null, token);
        truncated.Truncated.Should().BeTrue();
        truncated.ContactIds.Should().HaveCount(2).And.BeSubsetOf(contacts);
        var complete = await reader.ReadMemberIdsAsync(ClvSegmentNames.HighValueActive, maximum: 3, visibleOwnerUserIds: null, token);
        complete.Truncated.Should().BeFalse();
        complete.ContactIds.Should().BeEquivalentTo(contacts);
    }

    [Fact]
    public async Task ClvMemberIds_UnstampedRun_ClassifiesAgainstTheWholeRunCutoff()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var ownedHigh = await CreateContactAsync(admin, "OwnedHigh", owner.UserId, token);
        var ownedLower = await CreateContactAsync(admin, "OwnedLower", owner.UserId, token);
        var otherHigh = await CreateContactAsync(admin, "OtherHigh", null, token);
        var otherHighest = await CreateContactAsync(admin, "OtherHighest", null, token);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            new Dictionary<Guid, (decimal Clv, decimal PAlive)>
            {
                [ownedHigh] = (100m, 0.9m),
                [ownedLower] = (90m, 0.9m),
                [otherHigh] = (1000m, 0.9m),
                [otherHighest] = (1000m, 0.9m),
            },
            cancellationToken: token);
        var day = DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime);
        await InsightsSeed.SeedRfmDayAsync(
            _factory,
            owner.OrganizationId,
            day,
            new Dictionary<Guid, Guid?>
            {
                [ownedHigh] = owner.UserId,
                [ownedLower] = owner.UserId,
                [otherHigh] = null,
                [otherHighest] = null,
            },
            token);

        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(owner.OrganizationId);
        var reader = scope.ServiceProvider.GetRequiredService<IClvSegmentReader>();
        var high = await reader.ReadMemberIdsAsync(ClvSegmentNames.HighValueActive, maximum: 10, visibleOwnerUserIds: [owner.UserId], token);
        high.ContactIds.Should().BeEmpty("the whole-run cutoff is 550, so the owned 100 and 90 are not high value");
        var low = await reader.ReadMemberIdsAsync(ClvSegmentNames.LowValueActive, maximum: 10, visibleOwnerUserIds: [owner.UserId], token);
        low.ContactIds.Should().BeEquivalentTo(new[] { ownedHigh, ownedLower });
    }

    private static async Task<Guid> CreateContactAsync(HttpClient admin, string name, Guid? ownerUserId, CancellationToken cancellationToken)
    {
        var body = new ContactBody(name, "Contact", null, null, null, DefaultCountry, null, null, ownerUserId, null);
        var created = await CrmApi.CreateContactAsync(admin, body, cancellationToken);
        return created.GetProperty(IdProperty).GetGuid();
    }
}
