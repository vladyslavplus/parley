using System.Net;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Crm;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Outbox.Messages;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Orders;

/// <summary>
/// Orders recorded by hand and cancelled: the record writes the order, its timeline entry, the contact's last order and the
/// integration event in one commit; a replay with the same key returns the same order; a seller cannot record for a contact
/// outside the seller's scope; a cancellation nets the order out once; and the summary counts both sides.
/// </summary>
public sealed class OrderRecordingTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const decimal OrderTotal = 125.50m;
    private const decimal CancelledTotal = 100m;
    private const decimal KeptTotal = 50m;
    private const int LineCount = 3;
    private const string SourceProperty = "source";
    private const string ContactNameProperty = "contactName";
    private const string TotalProperty = "totalAmount";
    private const string CancellationProperty = "isCancellation";
    private const string CancelledOrderProperty = "cancelledOrderId";
    private const string IsCancelledProperty = "isCancelled";
    private const string NetRevenueProperty = "netRevenue";
    private const string OrdersProperty = "orders";
    private const string CancellationsProperty = "cancellations";
    private const string CustomersProperty = "customers";
    private const string ContactProperty = "contactId";
    private const string ManualSource = OrderSources.Manual;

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
    public async Task RecordedOrder_IsStoredWithTimelineLastOrderAndIntegrationEvent()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactBody = ContactFaker.Create();
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, contactBody, token));
        var orderedAt = OrderedHoursAgo(2);

        var response = await OrderApi.RecordAsync(admin, contactId, orderedAt, OrderTotal, token, null);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var view = await AuthTestClient.ReadJsonAsync(response, token);
        var orderId = view.GetProperty("id").GetGuid();
        view.GetProperty(SourceProperty).GetString().Should().Be(ManualSource);
        view.GetProperty(ContactNameProperty).GetString().Should().Be($"{contactBody.FirstName} {contactBody.LastName}");
        view.GetProperty(TotalProperty).GetDecimal().Should().Be(OrderTotal);
        view.GetProperty(CancellationProperty).GetBoolean().Should().BeFalse();

        (await admin.GetAsync(IdentityApi.Route(CrmRoutes.OrderById, orderId), token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(owner.OrganizationId, db => db.Activities
            .Where(activity => activity.ContactId == contactId && activity.Type == ActivityTypes.OrderRecorded)
            .Select(activity => activity.Type)
            .ToListAsync(token))).Should().ContainSingle();
        (await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Id == contactId)
            .Select(contact => contact.LastOrderAt)
            .SingleAsync(token))).Should().Be(orderedAt.UtcDateTime);
        (await ReadAsync(owner.OrganizationId, db => db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .Where(message => message.Type == typeof(OrderRecorded).FullName)
            .Select(message => message.Payload)
            .ToListAsync(token))).Should().ContainSingle(payload => payload.Contains(orderId.ToString()));
    }

    [Fact]
    public async Task ReplayWithTheSameKey_ReturnsTheSameOrder_AndStoresOneOrder()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var key = Guid.NewGuid().ToString("N");
        var orderedAt = OrderedHoursAgo(1);

        var first = CrmApi.IdOf(await AuthTestClient.ReadJsonAsync(
            await OrderApi.RecordAsync(admin, contactId, orderedAt, OrderTotal, token, key), token));
        var second = CrmApi.IdOf(await AuthTestClient.ReadJsonAsync(
            await OrderApi.RecordAsync(admin, contactId, orderedAt, OrderTotal, token, key), token));

        second.Should().Be(first);
        (await ReadAsync(owner.OrganizationId, db => db.Orders
            .CountAsync(order => order.ContactId == contactId, token))).Should().Be(1);
    }

    [Fact]
    public async Task SalesRep_CannotRecordOrderForContactOutsideTheScope()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var rep = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var otherRep = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(
            admin,
            ContactFaker.CreateOwnedBy(otherRep.UserId),
            token));
        using var repClient = CrmApi.Client(_factory, rep.AccessToken);

        var response = await OrderApi.RecordAsync(repClient, contactId, OrderedHoursAgo(1), OrderTotal, token, null);

        (await CrmApi.FieldErrorCodeAsync(response, ContactProperty, token))
            .Should().Be(CrmErrorCodes.OrderContactNotFound);
    }

    [Fact]
    public async Task Cancellation_NetsTheOrderOutOnce_AndAPendingCancellationCannotBeCancelled()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var orderId = CrmApi.IdOf(await AuthTestClient.ReadJsonAsync(
            await OrderApi.RecordAsync(admin, contactId, OrderedHoursAgo(1), CancelledTotal, token, null), token));

        var cancellation = await AuthTestClient.ReadJsonAsync(await OrderApi.CancelAsync(admin, orderId, token), token);
        var cancellationId = cancellation.GetProperty("id").GetGuid();

        cancellation.GetProperty(CancellationProperty).GetBoolean().Should().BeTrue();
        cancellation.GetProperty(TotalProperty).GetDecimal().Should().Be(-CancelledTotal);
        cancellation.GetProperty(CancelledOrderProperty).GetGuid().Should().Be(orderId);
        (await OrderApi.CancelAsync(admin, orderId, token)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await OrderApi.CancelAsync(admin, cancellationId, token)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Id == contactId)
            .Select(contact => contact.LastOrderAt)
            .SingleAsync(token))).Should().BeNull();
        var original = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CrmRoutes.OrderById, orderId), token), token);
        original.GetProperty(IsCancelledProperty).GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Summary_CountsOrdersCancellationsAndNetRevenue()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var cancelledId = CrmApi.IdOf(await AuthTestClient.ReadJsonAsync(
            await OrderApi.RecordAsync(admin, contactId, OrderedHoursAgo(3), CancelledTotal, token, null), token));
        await OrderApi.RecordAsync(admin, contactId, OrderedHoursAgo(2), KeptTotal, token, null);
        (await OrderApi.CancelAsync(admin, cancelledId, token)).StatusCode.Should().Be(HttpStatusCode.Created);

        var summary = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(CrmRoutes.OrdersSummary, token), token);

        summary.GetProperty(OrdersProperty).GetInt32().Should().Be(2);
        summary.GetProperty(CancellationsProperty).GetInt32().Should().Be(1);
        summary.GetProperty(NetRevenueProperty).GetDecimal().Should().Be(KeptTotal);
        summary.GetProperty(CustomersProperty).GetInt32().Should().Be(1);
    }

    private static DateTimeOffset OrderedHoursAgo(int hours) =>
        WholeSecond(DateTimeOffset.UtcNow.AddHours(-hours));

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, instant.Second, TimeSpan.Zero);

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
