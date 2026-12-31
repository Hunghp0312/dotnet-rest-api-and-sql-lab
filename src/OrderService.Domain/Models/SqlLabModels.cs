namespace OrderService.Domain.Models;

public sealed record SqlServerStatusResponse(
    string DataSource,
    string ServerVersion,
    string Edition,
    string DatabaseName,
    string RecoveryModel,
    IReadOnlyDictionary<string, long> TableRowCounts);

public sealed record SqlSetupScriptResult(string ScriptName, long ElapsedMs, IReadOnlyList<string> Messages);

public sealed record SqlSetupResponse(string Server, string Edition, long TotalElapsedMs, IReadOnlyList<SqlSetupScriptResult> Scripts);

public sealed record SpCreateOrderRequest(int CustomerId = 1, int ProductId = 1, int Quantity = 2, string? Notes = "Created via REST API");

public sealed record SpCreateOrderResponse(
    int NewOrderId,
    int ProductId,
    int StockBefore,
    int StockAfter,
    int QuantityDeductedByTrigger,
    StockAuditEntry? LatestStockAudit);

public sealed record SqlOrderRow(
    int OrderId,
    int CustomerId,
    string FullName,
    DateTime OrderDate,
    string Status,
    decimal TotalAmount);

public sealed record SpPagedOrdersResponse(
    int PageNumber,
    int PageSize,
    int TotalMatchingRows,
    IReadOnlyList<SqlOrderRow> Items);

public sealed record MonthlySalesRow(
    DateTime SalesMonth,
    int OrderCount,
    decimal MonthlyRevenue,
    decimal RunningTotalRevenue,
    decimal? PreviousMonthRevenue,
    decimal? MoMGrowthPercent);

public sealed record UpsertProductRequest(
    string Sku,
    string ProductName,
    string Category,
    decimal UnitPrice,
    int StockQuantity);

public sealed record SqlProductRow(
    int ProductId,
    string Sku,
    string ProductName,
    string Category,
    decimal UnitPrice,
    int StockQuantity,
    bool IsActive,
    DateTime UpdatedAtUtc);

public sealed record UpdateSqlOrderStatusRequest(string NewStatus);

public sealed record OrderStatusAuditEntry(
    long AuditId,
    int OrderId,
    string OldStatus,
    string NewStatus,
    string ChangedBy,
    DateTime ChangedAtUtc);

public sealed record StockAuditEntry(
    long LogId,
    int ProductId,
    int OrderId,
    int QuantityDelta,
    string Reason,
    DateTime LoggedAtUtc);

public sealed record TriggerAuditsResponse(
    IReadOnlyList<OrderStatusAuditEntry> StatusAudits,
    IReadOnlyList<StockAuditEntry> StockAdjustments);

public sealed record SoftDeleteCustomerResponse(
    int CustomerId,
    string FullName,
    string Email,
    bool IsActive,
    string Note);

public sealed record QueryPlanExperimentResult(
    string Name,
    string QuerySql,
    int RowCount,
    long ElapsedMs,
    int LogicalReads,
    IReadOnlyList<string> PhysicalOperators,
    IReadOnlyList<string> StatisticsIoMessages);

public sealed record IndexBenchmarkResponse(
    QueryPlanExperimentResult ScanWithoutCoveringIndex,
    QueryPlanExperimentResult SeekWithCoveringIndex,
    QueryPlanExperimentResult NonSargableYearFunction,
    QueryPlanExperimentResult SargableDateRange,
    string Summary);

public sealed record IndexFragmentationRow(
    string TableName,
    string IndexName,
    string IndexType,
    long PageCount,
    decimal FragmentationPct,
    string RecommendedAction);

public sealed record TopQueryStatRow(
    long ExecutionCount,
    long TotalLogicalReads,
    long AvgLogicalReads,
    long TotalCpuMs,
    string QuerySnippet);

public sealed record BackupHistoryRow(
    string DatabaseName,
    string BackupType,
    DateTime BackupStartDate,
    DateTime BackupFinishDate,
    decimal CompressedMb,
    string PhysicalDeviceName);

public sealed record DbaDiagnosticsResponse(
    IReadOnlyList<IndexFragmentationRow> IndexFragmentation,
    IReadOnlyList<TopQueryStatRow> TopQueriesByLogicalReads,
    IReadOnlyList<BackupHistoryRow> RecentBackups,
    IReadOnlyList<string> CustomDatabaseRoles);

public sealed record DbaMaintenanceResponse(
    bool CheckDbPassed,
    bool ReorganizedOrdersIndexes,
    bool UpdatedOrdersStatistics,
    bool BackupVerified,
    long ElapsedMs,
    IReadOnlyList<string> SqlMessages);
