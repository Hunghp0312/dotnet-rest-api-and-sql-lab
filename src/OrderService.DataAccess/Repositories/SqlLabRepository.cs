using System.Data;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using OrderService.DataAccess.Options;
using OrderService.Domain.Exceptions;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.DataAccess.Repositories;

public sealed partial class SqlLabRepository(SqlLabConnectionOptions options) : ISqlLabRepository
{
    private static readonly Regex GoSplitter = MyGoSplitter();
    private static readonly Regex LogicalReadsRegex = MyLogicalReadsRegex();

    private async Task<SqlConnection> OpenConnectionAsync(bool useMasterDatabase, CancellationToken ct)
    {
        try
        {
            var conn = new SqlConnection(BuildConnectionString(useMasterDatabase));
            await conn.OpenAsync(ct);
            return conn;
        }
        catch (SqlException ex)
        {
            throw new DatabaseUnavailableException(
                $"{ex.Message} Ensure your local SQL Server Developer Edition is running and call POST /api/v2/sql-lab/setup.",
                ex);
        }
    }

    private string BuildConnectionString(bool useMasterDatabase = false)
    {
        var builder = new SqlConnectionStringBuilder(options.ConnectionString)
        {
            InitialCatalog = useMasterDatabase ? "master" : options.TargetDatabase
        };

        // Microsoft.Data.SqlClient 5+ defaults Encrypt=true; allow local dev SQL Server self-signed certs unless caller explicitly configured it.
        if (!options.ConnectionString.Contains("TrustServerCertificate", StringComparison.OrdinalIgnoreCase))
        {
            builder.TrustServerCertificate = true;
        }

        if (!options.ConnectionString.Contains("Connect Timeout", StringComparison.OrdinalIgnoreCase)
            && !options.ConnectionString.Contains("Connection Timeout", StringComparison.OrdinalIgnoreCase))
        {
            builder.ConnectTimeout = 5;
        }

        return builder.ConnectionString;
    }

    public async Task<SqlServerStatusResponse> GetStatusAsync(CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        string edition;
        string recoveryModel;

        await using (var infoCmd = new SqlCommand(
            """
            SELECT
                CAST(SERVERPROPERTY('Edition') AS NVARCHAR(128)) AS Edition,
                recovery_model_desc
            FROM sys.databases
            WHERE name = DB_NAME();
            """, conn))
        await using (var reader = await infoCmd.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            edition = reader.GetString(0);
            recoveryModel = reader.GetString(1);
        }

        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        await using (var countCmd = new SqlCommand(
            """
            SELECT t.name, SUM(p.rows) AS [RowCount]
            FROM sys.tables t
            JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0, 1)
            WHERE t.is_ms_shipped = 0
            GROUP BY t.name
            ORDER BY t.name;
            """, conn))
        await using (var reader = await countCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                counts[reader.GetString(0)] = reader.GetInt64(1);
            }
        }

        return new SqlServerStatusResponse(
            conn.DataSource,
            conn.ServerVersion,
            edition,
            conn.Database,
            recoveryModel,
            counts);
    }

    public async Task<SqlSetupResponse> InitializeLabAsync(string scriptsDirectory, CancellationToken ct)
    {
        if (!Directory.Exists(scriptsDirectory))
        {
            throw new DirectoryNotFoundException($"Could not locate SQL scripts directory: '{scriptsDirectory}'.");
        }

        var scriptFiles = Directory.GetFiles(scriptsDirectory, "*.sql")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totalSw = Stopwatch.StartNew();
        var results = new List<SqlSetupScriptResult>();

        await using var conn = await OpenConnectionAsync(useMasterDatabase: true, ct);
        var currentMessages = new List<string>();
        conn.InfoMessage += (_, e) => currentMessages.Add(e.Message);

        string edition;
        await using (var edCmd = new SqlCommand("SELECT CAST(SERVERPROPERTY('Edition') AS NVARCHAR(128));", conn))
        {
            edition = (string?)await edCmd.ExecuteScalarAsync(ct) ?? "Unknown";
        }

        foreach (var file in scriptFiles)
        {
            currentMessages = [];
            var sw = Stopwatch.StartNew();
            var sql = await File.ReadAllTextAsync(file, ct);
            var batches = GoSplitter.Split(sql)
                .Select(b => b.Trim())
                .Where(b => !string.IsNullOrWhiteSpace(b));

            foreach (var batch in batches)
            {
                await using var cmd = new SqlCommand(batch, conn) { CommandTimeout = 120 };
                await cmd.ExecuteNonQueryAsync(ct);
            }

            sw.Stop();
            results.Add(new SqlSetupScriptResult(Path.GetFileName(file), sw.ElapsedMilliseconds, currentMessages.ToList()));
        }

        totalSw.Stop();
        return new SqlSetupResponse(conn.DataSource, edition, totalSw.ElapsedMilliseconds, results);
    }

    public async Task<SpCreateOrderResponse> CreateOrderViaSpAsync(SpCreateOrderRequest request, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        int stockBefore;
        await using (var beforeCmd = new SqlCommand("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", conn))
        {
            beforeCmd.Parameters.AddWithValue("@ProductId", request.ProductId);
            var scalar = await beforeCmd.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException($"Product {request.ProductId} was not found.");
            stockBefore = Convert.ToInt32(scalar);
        }

        int newOrderId;
        try
        {
            await using var spCmd = new SqlCommand("dbo.usp_CreateOrder", conn) { CommandType = CommandType.StoredProcedure };
            spCmd.Parameters.AddWithValue("@CustomerId", request.CustomerId);
            spCmd.Parameters.AddWithValue("@ProductId", request.ProductId);
            spCmd.Parameters.AddWithValue("@Quantity", request.Quantity);
            spCmd.Parameters.AddWithValue("@Notes", (object?)request.Notes ?? DBNull.Value);

            var outParam = new SqlParameter("@NewOrderId", SqlDbType.Int) { Direction = ParameterDirection.Output };
            spCmd.Parameters.Add(outParam);

            await spCmd.ExecuteNonQueryAsync(ct);
            newOrderId = Convert.ToInt32(outParam.Value);
        }
        catch (SqlException ex) when (ex.Number is >= 50001 and <= 50010)
        {
            throw new ArgumentException(ex.Message, ex);
        }

        int stockAfter;
        await using (var afterCmd = new SqlCommand("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", conn))
        {
            afterCmd.Parameters.AddWithValue("@ProductId", request.ProductId);
            stockAfter = Convert.ToInt32(await afterCmd.ExecuteScalarAsync(ct));
        }

        StockAuditEntry? latestAudit = null;
        await using (var auditCmd = new SqlCommand(
            """
            SELECT TOP (1) LogId, ProductId, OrderId, QuantityDelta, Reason, LoggedAtUtc
            FROM dbo.StockAdjustmentLog
            WHERE OrderId = @OrderId
            ORDER BY LogId DESC;
            """, conn))
        {
            auditCmd.Parameters.AddWithValue("@OrderId", newOrderId);
            await using var reader = await auditCmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                latestAudit = new StockAuditEntry(
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.GetString(4),
                    reader.GetDateTime(5));
            }
        }

        return new SpCreateOrderResponse(
            newOrderId,
            request.ProductId,
            stockBefore,
            stockAfter,
            stockBefore - stockAfter,
            latestAudit);
    }

    public async Task<SpPagedOrdersResponse> GetCustomerOrdersPagedAsync(
        int? customerId, string? status, DateTime? fromDate, int pageNumber, int pageSize, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        await using var cmd = new SqlCommand("dbo.usp_GetCustomerOrdersPaged", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CustomerId", (object?)customerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@Status", string.IsNullOrWhiteSpace(status) ? DBNull.Value : status.Trim());
        cmd.Parameters.AddWithValue("@FromDate", (object?)fromDate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@PageNumber", pageNumber);
        cmd.Parameters.AddWithValue("@PageSize", pageSize);

        var rows = new List<SqlOrderRow>();
        var totalMatching = 0;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new SqlOrderRow(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetDateTime(3),
                reader.GetString(4),
                reader.GetDecimal(5)));
            totalMatching = reader.GetInt32(6);
        }

        return new SpPagedOrdersResponse(pageNumber, pageSize, totalMatching, rows);
    }

    public async Task<IReadOnlyList<MonthlySalesRow>> GetMonthlySalesSummaryAsync(int topMonths, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        await using var cmd = new SqlCommand("dbo.usp_GetMonthlySalesSummary", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@TopMonths", topMonths);

        var rows = new List<MonthlySalesRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new MonthlySalesRow(
                reader.GetDateTime(0),
                reader.GetInt32(1),
                reader.GetDecimal(2),
                reader.GetDecimal(3),
                reader.IsDBNull(4) ? null : reader.GetDecimal(4),
                reader.IsDBNull(5) ? null : reader.GetDecimal(5)));
        }

        return rows;
    }

    public async Task<SqlProductRow> UpsertProductAsync(UpsertProductRequest request, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        await using (var spCmd = new SqlCommand("dbo.usp_UpsertProduct", conn) { CommandType = CommandType.StoredProcedure })
        {
            spCmd.Parameters.AddWithValue("@Sku", request.Sku.Trim());
            spCmd.Parameters.AddWithValue("@ProductName", request.ProductName.Trim());
            spCmd.Parameters.AddWithValue("@Category", request.Category.Trim());
            spCmd.Parameters.AddWithValue("@UnitPrice", request.UnitPrice);
            spCmd.Parameters.AddWithValue("@StockQuantity", request.StockQuantity);
            await spCmd.ExecuteNonQueryAsync(ct);
        }

        await using var selectCmd = new SqlCommand(
            """
            SELECT ProductId, Sku, ProductName, Category, UnitPrice, StockQuantity, IsActive, UpdatedAtUtc
            FROM dbo.Products
            WHERE Sku = @Sku;
            """, conn);
        selectCmd.Parameters.AddWithValue("@Sku", request.Sku.Trim());

        await using var reader = await selectCmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        return new SqlProductRow(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetDecimal(4),
            reader.GetInt32(5),
            reader.GetBoolean(6),
            reader.GetDateTime(7));
    }

    public async Task<OrderStatusAuditEntry?> UpdateOrderStatusAsync(int orderId, string newStatus, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        await using (var updateCmd = new SqlCommand("UPDATE dbo.Orders SET Status = @Status WHERE OrderId = @OrderId;", conn))
        {
            updateCmd.Parameters.AddWithValue("@Status", newStatus);
            updateCmd.Parameters.AddWithValue("@OrderId", orderId);
            var affected = await updateCmd.ExecuteNonQueryAsync(ct);
            if (affected == 0)
            {
                throw new KeyNotFoundException($"Order {orderId} not found in {options.TargetDatabase}.");
            }
        }

        await using var auditCmd = new SqlCommand(
            """
            SELECT TOP (1) AuditId, OrderId, OldStatus, NewStatus, ChangedBy, ChangedAtUtc
            FROM dbo.OrderStatusAudit
            WHERE OrderId = @OrderId
            ORDER BY AuditId DESC;
            """, conn);
        auditCmd.Parameters.AddWithValue("@OrderId", orderId);

        await using var reader = await auditCmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new OrderStatusAuditEntry(
            reader.GetInt64(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetDateTime(5));
    }

    public async Task<SoftDeleteCustomerResponse> SoftDeleteCustomerAsync(int customerId, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        await using (var delCmd = new SqlCommand("DELETE FROM dbo.Customers WHERE CustomerId = @CustomerId;", conn))
        {
            delCmd.Parameters.AddWithValue("@CustomerId", customerId);
            await delCmd.ExecuteNonQueryAsync(ct);
        }

        await using var checkCmd = new SqlCommand(
            "SELECT CustomerId, FullName, Email, IsActive FROM dbo.Customers WHERE CustomerId = @CustomerId;", conn);
        checkCmd.Parameters.AddWithValue("@CustomerId", customerId);

        await using var reader = await checkCmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            throw new KeyNotFoundException($"Customer {customerId} not found in {options.TargetDatabase}.");
        }

        var isActive = reader.GetBoolean(3);
        return new SoftDeleteCustomerResponse(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            isActive,
            isActive
                ? "Customer is still active (check if trg_Customers_SoftDelete exists)."
                : "DELETE statement was intercepted by dbo.trg_Customers_SoftDelete (INSTEAD OF DELETE); row preserved with IsActive = 0.");
    }

    public async Task<TriggerAuditsResponse> GetTriggerAuditsAsync(int top, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        var statusAudits = new List<OrderStatusAuditEntry>();
        await using (var cmd = new SqlCommand(
            """
            SELECT TOP (@Top) AuditId, OrderId, OldStatus, NewStatus, ChangedBy, ChangedAtUtc
            FROM dbo.OrderStatusAudit
            ORDER BY AuditId DESC;
            """, conn))
        {
            cmd.Parameters.AddWithValue("@Top", top);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                statusAudits.Add(new OrderStatusAuditEntry(
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetDateTime(5)));
            }
        }

        var stockAudits = new List<StockAuditEntry>();
        await using (var cmd = new SqlCommand(
            """
            SELECT TOP (@Top) LogId, ProductId, OrderId, QuantityDelta, Reason, LoggedAtUtc
            FROM dbo.StockAdjustmentLog
            ORDER BY LogId DESC;
            """, conn))
        {
            cmd.Parameters.AddWithValue("@Top", top);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                stockAudits.Add(new StockAuditEntry(
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.GetString(4),
                    reader.GetDateTime(5)));
            }
        }

        return new TriggerAuditsResponse(statusAudits, stockAudits);
    }

    public async Task<IndexBenchmarkResponse> RunIndexBenchmarkAsync(int customerId, string status, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        var scan = await ExecutePlanExperimentAsync(
            conn,
            "Clustered Index Scan (FORCESCAN / No Non-Clustered Index)",
            "SELECT OrderId, OrderDate, TotalAmount FROM dbo.Orders WITH (INDEX(PK_Orders)) WHERE CustomerId = @CustomerId AND Status = @Status;",
            [new SqlParameter("@CustomerId", customerId), new SqlParameter("@Status", status)],
            ct);

        var coveringSeek = await ExecutePlanExperimentAsync(
            conn,
            "Covering Non-Clustered Index Seek (IX_Orders_CustomerId_Status_Covering)",
            "SELECT OrderId, OrderDate, TotalAmount FROM dbo.Orders WHERE CustomerId = @CustomerId AND Status = @Status;",
            [new SqlParameter("@CustomerId", customerId), new SqlParameter("@Status", status)],
            ct);

        var nonSargable = await ExecutePlanExperimentAsync(
            conn,
            "Non-SARGable Predicate (YEAR(OrderDate) = 2026)",
            "SELECT COUNT(*) AS OrdersIn2026 FROM dbo.Orders WHERE YEAR(OrderDate) = 2026;",
            [],
            ct);

        var sargable = await ExecutePlanExperimentAsync(
            conn,
            "SARGable Range Predicate (OrderDate >= '2026-01-01' AND OrderDate < '2027-01-01')",
            "SELECT COUNT(*) AS OrdersIn2026 FROM dbo.Orders WHERE OrderDate >= '2026-01-01' AND OrderDate < '2027-01-01';",
            [],
            ct);

        var reductionPct = scan.LogicalReads > 0
            ? Math.Round((1.0 - (double)coveringSeek.LogicalReads / scan.LogicalReads) * 100.0, 1)
            : 0;

        var summary = $"Covering index reduced logical reads from {scan.LogicalReads} to {coveringSeek.LogicalReads} ({reductionPct}% reduction). " +
                      $"SARGable date range used {sargable.LogicalReads} logical reads vs {nonSargable.LogicalReads} for YEAR(OrderDate).";

        return new IndexBenchmarkResponse(scan, coveringSeek, nonSargable, sargable, summary);
    }

    public async Task<DbaDiagnosticsResponse> GetDbaDiagnosticsAsync(CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);

        var fragmentation = new List<IndexFragmentationRow>();
        await using (var fragCmd = new SqlCommand(
            """
            SELECT
                OBJECT_NAME(ips.object_id) AS TableName,
                i.name AS IndexName,
                ips.index_type_desc AS IndexType,
                ips.page_count AS [PageCount],
                CAST(ips.avg_fragmentation_in_percent AS DECIMAL(5,2)) AS FragmentationPct,
                CASE
                    WHEN ips.page_count < 10 THEN 'SKIP (small)'
                    WHEN ips.avg_fragmentation_in_percent >= 30 THEN 'REBUILD'
                    WHEN ips.avg_fragmentation_in_percent >= 5 THEN 'REORGANIZE'
                    ELSE 'OK'
                END AS RecommendedAction
            FROM sys.dm_db_index_physical_stats(DB_ID(), NULL, NULL, NULL, 'LIMITED') ips
            JOIN sys.indexes i ON i.object_id = ips.object_id AND i.index_id = ips.index_id
            WHERE i.name IS NOT NULL
            ORDER BY ips.avg_fragmentation_in_percent DESC;
            """, conn))
        await using (var reader = await fragCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                fragmentation.Add(new IndexFragmentationRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetDecimal(4),
                    reader.GetString(5)));
            }
        }

        var topQueries = new List<TopQueryStatRow>();
        await using (var queryCmd = new SqlCommand(
            """
            SELECT TOP (5)
                qs.execution_count,
                qs.total_logical_reads,
                qs.total_logical_reads / NULLIF(qs.execution_count, 0) AS avg_logical_reads,
                qs.total_worker_time / 1000 AS total_cpu_ms,
                LEFT(LTRIM(REPLACE(REPLACE(st.text, CHAR(13), ' '), CHAR(10), ' ')), 120) AS query_snippet
            FROM sys.dm_exec_query_stats qs
            CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) st
            WHERE st.dbid = DB_ID()
            ORDER BY qs.total_logical_reads DESC;
            """, conn))
        await using (var reader = await queryCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                topQueries.Add(new TopQueryStatRow(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? 0 : reader.GetInt64(2),
                    reader.GetInt64(3),
                    reader.GetString(4)));
            }
        }

        var backups = new List<BackupHistoryRow>();
        await using (var bakCmd = new SqlCommand(
            """
            SELECT TOP (5)
                bs.database_name,
                CASE bs.type WHEN 'D' THEN 'FULL' WHEN 'I' THEN 'DIFF' WHEN 'L' THEN 'LOG' ELSE bs.type END AS backup_type,
                bs.backup_start_date,
                bs.backup_finish_date,
                CAST(bs.compressed_backup_size / 1024.0 / 1024.0 AS DECIMAL(10,2)) AS compressed_mb,
                bmf.physical_device_name
            FROM msdb.dbo.backupset bs
            JOIN msdb.dbo.backupmediafamily bmf ON bmf.media_set_id = bs.media_set_id
            WHERE bs.database_name = DB_NAME()
            ORDER BY bs.backup_start_date DESC;
            """, conn))
        await using (var reader = await bakCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                backups.Add(new BackupHistoryRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetDateTime(2),
                    reader.GetDateTime(3),
                    reader.GetDecimal(4),
                    reader.GetString(5)));
            }
        }

        var roles = new List<string>();
        await using (var roleCmd = new SqlCommand(
            """
            SELECT name
            FROM sys.database_principals
            WHERE type = 'R' AND is_fixed_role = 0 AND name <> 'public'
            ORDER BY name;
            """, conn))
        await using (var reader = await roleCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                roles.Add(reader.GetString(0));
            }
        }

        return new DbaDiagnosticsResponse(fragmentation, topQueries, backups, roles);
    }

    public async Task<DbaMaintenanceResponse> RunDbaMaintenanceAsync(bool includeBackup, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var messages = new List<string>();

        await using var conn = await OpenConnectionAsync(useMasterDatabase: false, ct);
        conn.InfoMessage += (_, e) => messages.Add(e.Message);

        await using (var checkCmd = new SqlCommand("DBCC CHECKDB (N'ShopLabDb') WITH NO_INFOMSGS, ALL_ERRORMSGS;", conn) { CommandTimeout = 120 })
        {
            await checkCmd.ExecuteNonQueryAsync(ct);
            messages.Add("DBCC CHECKDB completed with 0 errors.");
        }

        await using (var maintCmd = new SqlCommand("ALTER INDEX ALL ON dbo.Orders REORGANIZE; UPDATE STATISTICS dbo.Orders WITH FULLSCAN;", conn) { CommandTimeout = 120 })
        {
            await maintCmd.ExecuteNonQueryAsync(ct);
            messages.Add("Reorganized indexes and updated statistics (FULLSCAN) on dbo.Orders.");
        }

        var backupVerified = false;
        if (includeBackup)
        {
            const string backupSql =
                """
                DECLARE @BackupDir NVARCHAR(512) = CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(512));
                IF RIGHT(@BackupDir, 1) NOT IN ('\', '/')
                    SET @BackupDir = @BackupDir + CASE WHEN CHARINDEX('/', @BackupDir) > 0 THEN '/' ELSE '\' END;

                DECLARE @FullFile NVARCHAR(600) = @BackupDir + N'ShopLabDb_ApiFull.bak';
                BACKUP DATABASE ShopLabDb TO DISK = @FullFile WITH INIT, COMPRESSION, CHECKSUM, NAME = N'ShopLabDb-ApiFull';
                RESTORE VERIFYONLY FROM DISK = @FullFile WITH CHECKSUM;
                """;
            await using var backupCmd = new SqlCommand(backupSql, conn) { CommandTimeout = 120 };
            await backupCmd.ExecuteNonQueryAsync(ct);
            backupVerified = true;
            messages.Add("FULL backup created and verified with RESTORE VERIFYONLY WITH CHECKSUM.");
        }

        sw.Stop();
        return new DbaMaintenanceResponse(
            CheckDbPassed: true,
            ReorganizedOrdersIndexes: true,
            UpdatedOrdersStatistics: true,
            BackupVerified: backupVerified,
            ElapsedMs: sw.ElapsedMilliseconds,
            SqlMessages: messages);
    }

    private static async Task<QueryPlanExperimentResult> ExecutePlanExperimentAsync(
        SqlConnection conn,
        string name,
        string querySql,
        SqlParameter[] parameters,
        CancellationToken ct)
    {
        var ioMessages = new List<string>();
        SqlInfoMessageEventHandler handler = (_, e) => ioMessages.Add(e.Message);
        conn.InfoMessage += handler;

        try
        {
            await using (var onCmd = new SqlCommand("SET STATISTICS IO ON; SET STATISTICS XML ON;", conn))
            {
                await onCmd.ExecuteNonQueryAsync(ct);
            }

            var sw = Stopwatch.StartNew();
            var rowCount = 0;
            string? planXml = null;

            await using (var cmd = new SqlCommand(querySql, conn))
            {
                cmd.Parameters.AddRange(parameters);
                await using var reader = await cmd.ExecuteReaderAsync(ct);

                while (await reader.ReadAsync(ct))
                {
                    rowCount++;
                }

                if (await reader.NextResultAsync(ct) && await reader.ReadAsync(ct))
                {
                    planXml = reader.GetString(0);
                }
            }

            sw.Stop();

            await using (var offCmd = new SqlCommand("SET STATISTICS XML OFF; SET STATISTICS IO OFF;", conn))
            {
                await offCmd.ExecuteNonQueryAsync(ct);
            }

            var logicalReads = ioMessages
                .SelectMany(m => LogicalReadsRegex.Matches(m).Select(match => int.Parse(match.Groups[1].Value)))
                .Sum();

            var operators = ExtractPhysicalOperators(planXml);
            return new QueryPlanExperimentResult(name, querySql, rowCount, sw.ElapsedMilliseconds, logicalReads, operators, ioMessages);
        }
        finally
        {
            conn.InfoMessage -= handler;
        }
    }

    private static IReadOnlyList<string> ExtractPhysicalOperators(string? planXml)
    {
        if (string.IsNullOrWhiteSpace(planXml))
        {
            return [];
        }

        try
        {
            var doc = XDocument.Parse(planXml);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "RelOp")
                .Select(e =>
                {
                    var op = e.Attribute("PhysicalOp")?.Value ?? "Unknown";
                    var obj = e.Descendants().FirstOrDefault(d => d.Name.LocalName == "Object");
                    var index = obj?.Attribute("Index")?.Value;
                    return string.IsNullOrEmpty(index) ? op : $"{op} ({index.Trim('[', ']')})";
                })
                .Distinct()
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex MyGoSplitter();

    [GeneratedRegex(@"logical reads (\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex MyLogicalReadsRegex();
}
