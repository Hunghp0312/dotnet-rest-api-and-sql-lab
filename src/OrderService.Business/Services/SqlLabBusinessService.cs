using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.Business.Services;

public sealed class SqlLabBusinessService(ISqlLabRepository repository, string scriptsDirectory) : ISqlLabService
{
    private static readonly string[] AllowedStatuses = ["Pending", "Confirmed", "Shipped", "Cancelled"];

    public Task<SqlServerStatusResponse> GetStatusAsync(CancellationToken ct) =>
        repository.GetStatusAsync(ct);

    public Task<SqlSetupResponse> InitializeLabAsync(CancellationToken ct) =>
        repository.InitializeLabAsync(scriptsDirectory, ct);

    public Task<SpCreateOrderResponse> CreateOrderViaSpAsync(SpCreateOrderRequest request, CancellationToken ct)
    {
        if (request.Quantity <= 0)
        {
            throw new ArgumentException("Quantity must be greater than zero.");
        }

        return repository.CreateOrderViaSpAsync(request, ct);
    }

    public Task<SpPagedOrdersResponse> GetCustomerOrdersPagedAsync(
        int? customerId, string? status, DateTime? fromDate, int pageNumber, int pageSize, CancellationToken ct)
    {
        var safePage = Math.Max(1, pageNumber);
        var safeSize = Math.Clamp(pageSize, 1, 100);
        return repository.GetCustomerOrdersPagedAsync(customerId, status, fromDate, safePage, safeSize, ct);
    }

    public Task<IReadOnlyList<MonthlySalesRow>> GetMonthlySalesSummaryAsync(int topMonths, CancellationToken ct) =>
        repository.GetMonthlySalesSummaryAsync(Math.Clamp(topMonths, 1, 60), ct);

    public Task<SqlProductRow> UpsertProductAsync(UpsertProductRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Sku))
        {
            throw new ArgumentException("SKU must not be empty.");
        }

        if (request.UnitPrice <= 0)
        {
            throw new ArgumentException("UnitPrice must be greater than zero.");
        }

        return repository.UpsertProductAsync(request, ct);
    }

    public async Task<OrderStatusAuditEntry> UpdateOrderStatusAsync(int orderId, string newStatus, CancellationToken ct)
    {
        if (!AllowedStatuses.Contains(newStatus, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"NewStatus must be one of: {string.Join(", ", AllowedStatuses)}.");
        }

        var normalizedStatus = AllowedStatuses.First(s => s.Equals(newStatus, StringComparison.OrdinalIgnoreCase));
        var audit = await repository.UpdateOrderStatusAsync(orderId, normalizedStatus, ct);
        return audit ?? new OrderStatusAuditEntry(0, orderId, normalizedStatus, normalizedStatus, "no-change", DateTime.UtcNow);
    }

    public Task<SoftDeleteCustomerResponse> SoftDeleteCustomerAsync(int customerId, CancellationToken ct) =>
        repository.SoftDeleteCustomerAsync(customerId, ct);

    public Task<TriggerAuditsResponse> GetTriggerAuditsAsync(int top, CancellationToken ct) =>
        repository.GetTriggerAuditsAsync(Math.Clamp(top, 1, 100), ct);

    public Task<IndexBenchmarkResponse> RunIndexBenchmarkAsync(int customerId, string status, CancellationToken ct) =>
        repository.RunIndexBenchmarkAsync(customerId, status, ct);

    public Task<DbaDiagnosticsResponse> GetDbaDiagnosticsAsync(CancellationToken ct) =>
        repository.GetDbaDiagnosticsAsync(ct);

    public Task<DbaMaintenanceResponse> RunDbaMaintenanceAsync(bool includeBackup, CancellationToken ct) =>
        repository.RunDbaMaintenanceAsync(includeBackup, ct);
}
