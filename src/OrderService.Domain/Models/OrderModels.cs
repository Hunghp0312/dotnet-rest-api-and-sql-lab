namespace OrderService.Domain.Models;

public sealed record LinkDto(string Href, string Rel, string Method);

public sealed record Resource<T>(T Data, IReadOnlyList<LinkDto> Links);

public sealed record PagedResource<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<LinkDto> Links);

public sealed record OrderItemDto(string Sku, string ProductName, int Quantity, decimal UnitPrice);

public sealed record CreateOrderV1Request(
    string CustomerEmail,
    List<OrderItemDto> Items);

public sealed record CreateOrderV2Request(
    string CustomerEmail,
    string Currency,
    string ShippingAddress,
    List<OrderItemDto> Items);

public sealed record OrderV1Dto(
    Guid Id,
    string CustomerEmail,
    string Status,
    decimal TotalAmount,
    IReadOnlyList<OrderItemDto> Items,
    DateTimeOffset CreatedAtUtc);

public sealed record OrderV2Dto(
    Guid Id,
    string CustomerEmail,
    string Status,
    string Currency,
    string ShippingAddress,
    string? TrackingNumber,
    decimal Subtotal,
    decimal TaxAmount,
    decimal GrandTotal,
    IReadOnlyList<OrderItemDto> Items,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

public sealed record OrderTransitionResult(
    bool Succeeded,
    bool NotFound,
    OrderService.Domain.Entities.OrderEntity? Order,
    string? Error);

public sealed record PagedOrdersResult(
    IReadOnlyList<OrderService.Domain.Entities.OrderEntity> Orders,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
