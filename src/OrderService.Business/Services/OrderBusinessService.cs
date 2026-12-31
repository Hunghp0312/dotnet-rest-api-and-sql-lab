using OrderService.Domain.Entities;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.Business.Services;

public sealed class OrderBusinessService(IOrderRepository repository) : IOrderService
{
    public PagedOrdersResult GetPaged(int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var (orders, totalCount) = repository.GetPaged(page, pageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));

        return new PagedOrdersResult(orders, page, pageSize, totalCount, totalPages);
    }

    public OrderEntity? GetById(Guid id) => repository.GetById(id);

    public OrderEntity CreateV1(CreateOrderV1Request request)
    {
        var entity = new OrderEntity
        {
            CustomerEmail = request.CustomerEmail.Trim(),
            Items = request.Items
        };

        return repository.Add(entity);
    }

    public OrderEntity CreateV2(CreateOrderV2Request request)
    {
        var entity = new OrderEntity
        {
            CustomerEmail = request.CustomerEmail.Trim(),
            Currency = request.Currency.ToUpperInvariant(),
            ShippingAddress = request.ShippingAddress.Trim(),
            Items = request.Items
        };

        return repository.Add(entity);
    }

    public OrderTransitionResult Confirm(Guid id) =>
        Transition(id, order =>
        {
            if (order.Status != OrderStatus.Pending) return false;
            order.Status = OrderStatus.Confirmed;
            return true;
        });

    public OrderTransitionResult Ship(Guid id) =>
        Transition(id, order =>
        {
            if (order.Status != OrderStatus.Confirmed) return false;
            order.Status = OrderStatus.Shipped;
            order.TrackingNumber = $"TRK-{order.Id.ToString("N")[..8].ToUpperInvariant()}";
            return true;
        });

    public OrderTransitionResult Cancel(Guid id) =>
        Transition(id, order =>
        {
            if (order.Status is not (OrderStatus.Pending or OrderStatus.Confirmed)) return false;
            order.Status = OrderStatus.Cancelled;
            return true;
        });

    public OrderV1Dto MapToV1Dto(OrderEntity order) =>
        new(
            order.Id,
            order.CustomerEmail,
            order.Status.ToString(),
            order.Subtotal,
            order.Items,
            order.CreatedAtUtc);

    public OrderV2Dto MapToV2Dto(OrderEntity order) =>
        new(
            order.Id,
            order.CustomerEmail,
            order.Status.ToString(),
            order.Currency,
            order.ShippingAddress,
            order.TrackingNumber,
            order.Subtotal,
            order.TaxAmount,
            order.GrandTotal,
            order.Items,
            order.CreatedAtUtc,
            order.UpdatedAtUtc);

    private OrderTransitionResult Transition(Guid id, Func<OrderEntity, bool> transition)
    {
        if (!repository.TryTransition(id, transition, out var updated, out var error))
        {
            return new OrderTransitionResult(
                Succeeded: false,
                NotFound: updated is null,
                Order: updated,
                Error: error);
        }

        return new OrderTransitionResult(
            Succeeded: true,
            NotFound: false,
            Order: updated,
            Error: null);
    }
}
