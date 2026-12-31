using OrderService.Domain.Models;

namespace OrderService.Domain.Entities;

public enum OrderStatus
{
    Pending,
    Confirmed,
    Shipped,
    Cancelled
}

public sealed class OrderEntity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string CustomerEmail { get; init; }
    public string Currency { get; init; } = "USD";
    public string ShippingAddress { get; init; } = "Not provided (v1)";
    public string? TrackingNumber { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public required List<OrderItemDto> Items { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public decimal Subtotal => Items.Sum(i => i.Quantity * i.UnitPrice);
    public decimal TaxAmount => Math.Round(Subtotal * 0.10m, 2);
    public decimal GrandTotal => Subtotal + TaxAmount;
}
