using System.Collections.Concurrent;
using OrderService.Domain.Entities;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.DataAccess.Repositories;

public sealed class InMemoryOrderRepository : IOrderRepository
{
    private readonly ConcurrentDictionary<Guid, OrderEntity> _orders = new();
    private readonly object _transitionLock = new();

    public InMemoryOrderRepository()
    {
        // Seed initial sample orders so GET /orders has data immediately
        var sample1 = new OrderEntity
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            CustomerEmail = "alice@example.com",
            Currency = "USD",
            ShippingAddress = "100 Cloud Way, Seattle, WA 98101",
            Status = OrderStatus.Pending,
            Items =
            [
                new OrderItemDto("KBD-1001", "Mechanical Keyboard", 1, 149.99m),
                new OrderItemDto("MSE-2040", "Ergonomic Mouse", 2, 59.50m)
            ]
        };

        var sample2 = new OrderEntity
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            CustomerEmail = "bob@example.com",
            Currency = "EUR",
            ShippingAddress = "42 Tech Blvd, Berlin 10115",
            Status = OrderStatus.Confirmed,
            Items =
            [
                new OrderItemDto("MON-3099", "4K USB-C Monitor", 1, 420.00m)
            ]
        };

        _orders[sample1.Id] = sample1;
        _orders[sample2.Id] = sample2;
    }

    public OrderEntity Add(OrderEntity order)
    {
        _orders[order.Id] = order;
        return order;
    }

    public OrderEntity? GetById(Guid id) => _orders.GetValueOrDefault(id);

    public (IReadOnlyList<OrderEntity> Items, int TotalCount) GetPaged(int page, int pageSize)
    {
        var ordered = _orders.Values.OrderByDescending(o => o.CreatedAtUtc).ThenBy(o => o.Id).ToList();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return (items, ordered.Count);
    }

    public bool TryTransition(Guid id, Func<OrderEntity, bool> transition, out OrderEntity? updated, out string? error)
    {
        lock (_transitionLock)
        {
            if (!_orders.TryGetValue(id, out var order))
            {
                updated = null;
                error = "Order not found.";
                return false;
            }

            if (!transition(order))
            {
                updated = order;
                error = $"Invalid state transition from status '{order.Status}'.";
                return false;
            }

            order.UpdatedAtUtc = DateTimeOffset.UtcNow;
            updated = order;
            error = null;
            return true;
        }
    }
}
