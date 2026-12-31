using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OrderService.Api.Middleware;
using OrderService.Domain.Exceptions;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.Api.Controllers.V2;

/// <summary>
/// Presentation-layer endpoints exercising Exercise 3 (SQL Server Developer Edition, T-SQL Stored Procedures,
/// Triggers, Indexes/Execution Plans, and DBA Tasks) via the Business and DataAccess layers.
/// </summary>
[ApiController]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/sql-lab")]
[Route("api/sql-lab")]
[EnableRateLimiting("api-fixed")]
[Produces("application/json")]
public sealed class SqlLabController(ISqlLabService sqlLab) : ControllerBase
{
    /// <summary>Verifies SQL Server Developer Edition connectivity, recovery model, and ShopLabDb table row counts.</summary>
    [HttpGet("status")]
    [ProducesResponseType(typeof(SqlServerStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> GetStatus(CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.GetStatusAsync(ct));

    /// <summary>Runs scripts 01-07 from scripts/ to create ShopLabDb, seed ~45k rows, SPs, triggers, indexes, and DBA tasks.</summary>
    [HttpPost("setup")]
    [ProducesResponseType(typeof(SqlSetupResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> SetupLab(CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.InitializeLabAsync(ct));

    /// <summary>Stored Procedure + Trigger Demo: calls dbo.usp_CreateOrder (UPDLOCK/HOLDLOCK) and shows trg_OrderItems_AdjustInventory deducting stock.</summary>
    [HttpPost("sp/orders")]
    [Idempotent(required: false)]
    [ProducesResponseType(typeof(SpCreateOrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> CreateOrderViaSp([FromBody] SpCreateOrderRequest request, CancellationToken ct)
    {
        try
        {
            var result = await sqlLab.CreateOrderViaSpAsync(request, ct);
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    /// <summary>Stored Procedure Demo: calls dbo.usp_GetCustomerOrdersPaged with optional filters, OFFSET/FETCH, and OPTION (RECOMPILE).</summary>
    [HttpGet("sp/orders")]
    [ProducesResponseType(typeof(SpPagedOrdersResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> GetOrdersPaged(
        [FromQuery] int? customerId = null,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default) =>
        ExecuteSqlActionAsync(() => sqlLab.GetCustomerOrdersPagedAsync(customerId, status, fromDate, page, pageSize, ct));

    /// <summary>Stored Procedure Analytics Demo: calls dbo.usp_GetMonthlySalesSummary (CTEs, running SUM() OVER, LAG() MoM growth).</summary>
    [HttpGet("sp/monthly-sales")]
    [ProducesResponseType(typeof(IReadOnlyList<MonthlySalesRow>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetMonthlySales([FromQuery] int topMonths = 12, CancellationToken ct = default) =>
        ExecuteSqlActionAsync(() => sqlLab.GetMonthlySalesSummaryAsync(topMonths, ct));

    /// <summary>Stored Procedure Upsert Demo: calls dbo.usp_UpsertProduct (atomic UPDATE WITH UPDLOCK/HOLDLOCK or INSERT).</summary>
    [HttpPut("sp/products")]
    [ProducesResponseType(typeof(SqlProductRow), StatusCodes.Status200OK)]
    public Task<IActionResult> UpsertProduct([FromBody] UpsertProductRequest request, CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.UpsertProductAsync(request, ct));

    /// <summary>Trigger Demo (AFTER UPDATE): updates dbo.Orders.Status to fire dbo.trg_Orders_AuditStatusChange and returns the audit row.</summary>
    [HttpPost("triggers/orders/{orderId:int}/status")]
    [ProducesResponseType(typeof(OrderStatusAuditEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<IActionResult> UpdateOrderStatus(int orderId, [FromBody] UpdateSqlOrderStatusRequest request, CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.UpdateOrderStatusAsync(orderId, request.NewStatus, ct));

    /// <summary>Trigger Demo (INSTEAD OF DELETE): runs DELETE on dbo.Customers; trg_Customers_SoftDelete preserves the row with IsActive = 0.</summary>
    [HttpDelete("triggers/customers/{customerId:int}")]
    [ProducesResponseType(typeof(SoftDeleteCustomerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<IActionResult> SoftDeleteCustomer(int customerId, CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.SoftDeleteCustomerAsync(customerId, ct));

    /// <summary>Reads the latest audit entries written by dbo.trg_Orders_AuditStatusChange and dbo.trg_OrderItems_AdjustInventory.</summary>
    [HttpGet("triggers/audits")]
    [ProducesResponseType(typeof(TriggerAuditsResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> GetTriggerAudits([FromQuery] int top = 15, CancellationToken ct = default) =>
        ExecuteSqlActionAsync(() => sqlLab.GetTriggerAuditsAsync(top, ct));

    /// <summary>Indexes and Execution Plans Demo: benchmarks Clustered Index Scan vs Covering Index Seek and Non-SARGable vs SARGable queries with live XML plan operators and logical reads.</summary>
    [HttpGet("indexes/benchmark")]
    [ProducesResponseType(typeof(IndexBenchmarkResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> RunIndexBenchmark(
        [FromQuery] int customerId = 42,
        [FromQuery] string status = "Shipped",
        CancellationToken ct = default) =>
        ExecuteSqlActionAsync(() => sqlLab.RunIndexBenchmarkAsync(customerId, status, ct));

    /// <summary>DBA Diagnostics Demo: queries live SQL Server DMVs for index fragmentation, top logical-read queries, backup history, and least-privilege roles.</summary>
    [HttpGet("dba/diagnostics")]
    [ProducesResponseType(typeof(DbaDiagnosticsResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> GetDbaDiagnostics(CancellationToken ct) =>
        ExecuteSqlActionAsync(() => sqlLab.GetDbaDiagnosticsAsync(ct));

    /// <summary>DBA Maintenance Demo: runs DBCC CHECKDB, REORGANIZE + UPDATE STATISTICS FULLSCAN on dbo.Orders, and optional verified FULL backup.</summary>
    [HttpPost("dba/maintenance")]
    [ProducesResponseType(typeof(DbaMaintenanceResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> RunDbaMaintenance([FromQuery] bool includeBackup = true, CancellationToken ct = default) =>
        ExecuteSqlActionAsync(() => sqlLab.RunDbaMaintenanceAsync(includeBackup, ct));

    private async Task<IActionResult> ExecuteSqlActionAsync<T>(Func<Task<T>> action)
    {
        try
        {
            var result = await action();
            return Ok(result);
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    private IActionResult HandleError(Exception ex) => ex switch
    {
        KeyNotFoundException notFound => NotFound(new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Record Not Found",
            Detail = notFound.Message
        }),
        ArgumentException argEx => BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid SQL Lab Request",
            Detail = argEx.Message
        }),
        InvalidOperationException invalid => BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid SQL Lab Request",
            Detail = invalid.Message
        }),
        DatabaseUnavailableException dbEx => StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = "SQL Server Unavailable or ShopLabDb Not Initialized",
            Detail = dbEx.Message
        }),
        _ => StatusCode(StatusCodes.Status500InternalServerError, new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Unexpected SQL Lab Error",
            Detail = ex.Message
        })
    };
}
