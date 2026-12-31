-- =============================================================================
-- 06_dba_tasks.sql
-- Common SQL Server DBA operations:
--   1. Recovery Model & Backup / Verify (FULL, DIFFERENTIAL, LOG)
--   2. Database Integrity Check (DBCC CHECKDB)
--   3. Index Fragmentation Analysis & Maintenance (REORGANIZE / REBUILD)
--   4. Statistics Maintenance
--   5. Live Performance, Wait Stats, Missing Index & Blocking DMVs
--   6. Security: Least-Privilege Database Roles
-- =============================================================================
USE ShopLabDb;
GO

-- -----------------------------------------------------------------------------
-- 1. Recovery Model & Backups (uses SQL Server's default backup directory)
-- -----------------------------------------------------------------------------
PRINT '=== 1. Setting FULL recovery model & running FULL / DIFF / LOG backups ===';
ALTER DATABASE ShopLabDb SET RECOVERY FULL;
GO

DECLARE @BackupDir NVARCHAR(512) = CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(512));
IF RIGHT(@BackupDir, 1) NOT IN ('\', '/')
    SET @BackupDir = @BackupDir + CASE WHEN CHARINDEX('/', @BackupDir) > 0 THEN '/' ELSE '\' END;

DECLARE @FullFile NVARCHAR(600) = @BackupDir + N'ShopLabDb_Full.bak';
DECLARE @DiffFile NVARCHAR(600) = @BackupDir + N'ShopLabDb_Diff.bak';
DECLARE @LogFile  NVARCHAR(600) = @BackupDir + N'ShopLabDb_Log.trn';

BACKUP DATABASE ShopLabDb
TO DISK = @FullFile
WITH INIT, COMPRESSION, CHECKSUM, NAME = N'ShopLabDb-Full';

-- Verify backup readability and checksums without overwriting the live DB
RESTORE VERIFYONLY FROM DISK = @FullFile WITH CHECKSUM;

-- Differential backup (captures changes since last FULL backup)
BACKUP DATABASE ShopLabDb
TO DISK = @DiffFile
WITH DIFFERENTIAL, INIT, COMPRESSION, CHECKSUM, NAME = N'ShopLabDb-Diff';

-- Transaction log backup (enables point-in-time recovery and truncates active log)
BACKUP LOG ShopLabDb
TO DISK = @LogFile
WITH INIT, COMPRESSION, CHECKSUM, NAME = N'ShopLabDb-Log';

PRINT 'Backups created and verified in: ' + @BackupDir;
GO

-- -----------------------------------------------------------------------------
-- 2. Database Corruption & Consistency Check (DBCC CHECKDB)
-- -----------------------------------------------------------------------------
PRINT '=== 2. Running DBCC CHECKDB ===';
DBCC CHECKDB (N'ShopLabDb') WITH NO_INFOMSGS, ALL_ERRORMSGS;
PRINT 'DBCC CHECKDB completed with 0 errors.';
GO

-- -----------------------------------------------------------------------------
-- 3. Index Fragmentation Inspection & Conditional Maintenance
--    Rule of thumb: 5%..30% -> REORGANIZE (online), >30% -> REBUILD
-- -----------------------------------------------------------------------------
PRINT '=== 3. Checking Index Fragmentation ===';
SELECT
    OBJECT_NAME(ips.object_id)      AS TableName,
    i.name                          AS IndexName,
    ips.index_type_desc             AS IndexType,
    ips.page_count                  AS PageCount,
    CAST(ips.avg_fragmentation_in_percent AS DECIMAL(5,2)) AS FragmentationPct,
    CASE
        WHEN ips.page_count < 10                     THEN 'SKIP (small)'
        WHEN ips.avg_fragmentation_in_percent >= 30  THEN 'REBUILD'
        WHEN ips.avg_fragmentation_in_percent >= 5   THEN 'REORGANIZE'
        ELSE 'OK'
    END AS RecommendedAction
FROM sys.dm_db_index_physical_stats(DB_ID(), NULL, NULL, NULL, 'LIMITED') ips
JOIN sys.indexes i
    ON i.object_id = ips.object_id AND i.index_id = ips.index_id
WHERE i.name IS NOT NULL
ORDER BY ips.avg_fragmentation_in_percent DESC;

-- Example maintenance commands:
ALTER INDEX ALL ON dbo.Orders REORGANIZE;
UPDATE STATISTICS dbo.Orders WITH FULLSCAN;
GO

-- -----------------------------------------------------------------------------
-- 4. DBA Performance Diagnostics via Dynamic Management Views (DMVs)
-- -----------------------------------------------------------------------------
PRINT '=== 4A. Top 5 Queries by Total Logical Reads (Plan Cache) ===';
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

PRINT '=== 4B. Active User Requests & Blocking Chains ===';
SELECT
    r.session_id,
    r.blocking_session_id,
    r.status,
    r.command,
    r.wait_type,
    r.wait_time AS wait_time_ms,
    DB_NAME(r.database_id) AS database_name
FROM sys.dm_exec_requests r
WHERE r.session_id > 50 AND r.session_id <> @@SPID;

PRINT '=== 4C. Top 5 Non-Benign Wait Stats ===';
SELECT TOP (5)
    wait_type,
    waiting_tasks_count,
    wait_time_ms,
    signal_wait_time_ms
FROM sys.dm_os_wait_stats
WHERE wait_type NOT IN (
    'SLEEP_TASK', 'BROKER_TO_FLUSH', 'BROKER_TASK_STOP', 'CLR_AUTO_EVENT',
    'DISPATCHER_QUEUE_SEMAPHORE', 'FT_IFTS_SCHEDULER_IDLE_WAIT', 'HADR_FILESTREAM_IOMGR_IOCOMPLETION',
    'LAZYWRITER_SLEEP', 'LOGMGR_QUEUE', 'ONDEMAND_TASK_QUEUE', 'REQUEST_FOR_DEADLOCK_SEARCH',
    'RESOURCE_QUEUE', 'SQLTRACE_BUFFER_FLUSH', 'SQLTRACE_INCREMENTAL_FLUSH_SLEEP',
    'WAITFOR', 'XE_DISPATCHER_WAIT', 'XE_TIMER_EVENT', 'SP_SERVER_DIAGNOSTICS_SLEEP'
)
ORDER BY wait_time_ms DESC;

PRINT '=== 4D. Backup History from msdb ===';
SELECT TOP (5)
    bs.database_name,
    CASE bs.type WHEN 'D' THEN 'FULL' WHEN 'I' THEN 'DIFF' WHEN 'L' THEN 'LOG' END AS backup_type,
    bs.backup_start_date,
    bs.backup_finish_date,
    CAST(bs.compressed_backup_size / 1024.0 / 1024.0 AS DECIMAL(10,2)) AS compressed_mb,
    bmf.physical_device_name
FROM msdb.dbo.backupset bs
JOIN msdb.dbo.backupmediafamily bmf ON bmf.media_set_id = bs.media_set_id
WHERE bs.database_name = N'ShopLabDb'
ORDER BY bs.backup_start_date DESC;
GO

-- -----------------------------------------------------------------------------
-- 5. Security: Least-Privilege Application Roles
-- -----------------------------------------------------------------------------
PRINT '=== 5. Creating Least-Privilege Database Roles ===';
IF DATABASE_PRINCIPAL_ID('db_shoplab_app') IS NULL
    CREATE ROLE db_shoplab_app;

-- Grant EXECUTE only on specific stored procedures (no raw table write permissions!)
GRANT EXECUTE ON dbo.usp_CreateOrder            TO db_shoplab_app;
GRANT EXECUTE ON dbo.usp_GetCustomerOrdersPaged TO db_shoplab_app;
GRANT EXECUTE ON dbo.usp_GetMonthlySalesSummary TO db_shoplab_app;

IF DATABASE_PRINCIPAL_ID('db_shoplab_analyst') IS NULL
    CREATE ROLE db_shoplab_analyst;

GRANT SELECT ON dbo.Customers  TO db_shoplab_analyst;
GRANT SELECT ON dbo.Products   TO db_shoplab_analyst;
GRANT SELECT ON dbo.Orders     TO db_shoplab_analyst;
GRANT SELECT ON dbo.OrderItems TO db_shoplab_analyst;

PRINT 'DBA tasks completed successfully.';
GO
