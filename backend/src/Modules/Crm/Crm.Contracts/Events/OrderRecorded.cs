using Parley.SharedKernel.Outbox.Messages;

namespace Parley.Crm.Contracts.Events;

/// <summary>
/// An order was recorded or cancelled by hand. A cancellation is a separate negative row that points at the order it
/// cancels. <see cref="OrderedAt"/> is the instant of the order row the change concerns: the recorded order itself, or, for a
/// cancellation, the cancellation row, dated at the cancel time. Attribution reads orders by their own instant, so a
/// cancellation reaches the campaigns whose window contains the cancel time.
/// Carries identifiers and amounts only.
/// </summary>
public sealed record OrderRecorded : IntegrationEvent
{
    public Guid OrderId { get; init; }
    public Guid ContactId { get; init; }
    public DateTimeOffset OrderedAt { get; init; }
    public decimal TotalAmount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public bool IsCancellation { get; init; }
    public Guid? CancelledOrderId { get; init; }
    public string Source { get; init; } = string.Empty;
}
