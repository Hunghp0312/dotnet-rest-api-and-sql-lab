using OrderService.Domain.Entities;
using OrderService.Domain.Models;

namespace OrderService.Domain.Interfaces;

public interface IOrderRepository
{
    OrderEntity Add(OrderEntity order);
    OrderEntity? GetById(Guid id);
    (IReadOnlyList<OrderEntity> Items, int TotalCount) GetPaged(int page, int pageSize);
    bool TryTransition(Guid id, Func<OrderEntity, bool> transition, out OrderEntity? updated, out string? error);
}

public interface IIdempotencyStore
{
    IdempotencyRecord? Get(string key);
    bool TryAdd(string key, IdempotencyRecord record);
}

public interface ISqlLabRepository
{
    Task<SqlServerStatusResponse> GetStatusAsync(CancellationToken ct);
    Task<SqlSetupResponse> InitializeLabAsync(string scriptsDirectory, CancellationToken ct);
    Task<SpCreateOrderResponse> CreateOrderViaSpAsync(SpCreateOrderRequest request, CancellationToken ct);
    Task<SpPagedOrdersResponse> GetCustomerOrdersPagedAsync(int? customerId, string? status, DateTime? fromDate, int pageNumber, int pageSize, CancellationToken ct);
    Task<IReadOnlyList<MonthlySalesRow>> GetMonthlySalesSummaryAsync(int topMonths, CancellationToken ct);
    Task<SqlProductRow> UpsertProductAsync(UpsertProductRequest request, CancellationToken ct);
    Task<OrderStatusAuditEntry?> UpdateOrderStatusAsync(int orderId, string newStatus, CancellationToken ct);
    Task<SoftDeleteCustomerResponse> SoftDeleteCustomerAsync(int customerId, CancellationToken ct);
    Task<TriggerAuditsResponse> GetTriggerAuditsAsync(int top, CancellationToken ct);
    Task<IndexBenchmarkResponse> RunIndexBenchmarkAsync(int customerId, string status, CancellationToken ct);
    Task<DbaDiagnosticsResponse> GetDbaDiagnosticsAsync(CancellationToken ct);
    Task<DbaMaintenanceResponse> RunDbaMaintenanceAsync(bool includeBackup, CancellationToken ct);
}

public interface IOrderService
{
    PagedOrdersResult GetPaged(int page, int pageSize);
    OrderEntity? GetById(Guid id);
    OrderEntity CreateV1(CreateOrderV1Request request);
    OrderEntity CreateV2(CreateOrderV2Request request);
    OrderTransitionResult Confirm(Guid id);
    OrderTransitionResult Ship(Guid id);
    OrderTransitionResult Cancel(Guid id);
    OrderV1Dto MapToV1Dto(OrderEntity order);
    OrderV2Dto MapToV2Dto(OrderEntity order);
}

public interface ISqlLabService
{
    Task<SqlServerStatusResponse> GetStatusAsync(CancellationToken ct);
    Task<SqlSetupResponse> InitializeLabAsync(CancellationToken ct);
    Task<SpCreateOrderResponse> CreateOrderViaSpAsync(SpCreateOrderRequest request, CancellationToken ct);
    Task<SpPagedOrdersResponse> GetCustomerOrdersPagedAsync(int? customerId, string? status, DateTime? fromDate, int pageNumber, int pageSize, CancellationToken ct);
    Task<IReadOnlyList<MonthlySalesRow>> GetMonthlySalesSummaryAsync(int topMonths, CancellationToken ct);
    Task<SqlProductRow> UpsertProductAsync(UpsertProductRequest request, CancellationToken ct);
    Task<OrderStatusAuditEntry> UpdateOrderStatusAsync(int orderId, string newStatus, CancellationToken ct);
    Task<SoftDeleteCustomerResponse> SoftDeleteCustomerAsync(int customerId, CancellationToken ct);
    Task<TriggerAuditsResponse> GetTriggerAuditsAsync(int top, CancellationToken ct);
    Task<IndexBenchmarkResponse> RunIndexBenchmarkAsync(int customerId, string status, CancellationToken ct);
    Task<DbaDiagnosticsResponse> GetDbaDiagnosticsAsync(CancellationToken ct);
    Task<DbaMaintenanceResponse> RunDbaMaintenanceAsync(bool includeBackup, CancellationToken ct);
}
