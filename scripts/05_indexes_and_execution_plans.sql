-- =============================================================================
-- 05_indexes_and_execution_plans.sql
-- Hands-on lab comparing Clustered Index Scan vs. Index Seek + Key Lookup vs.
-- Covering Index (INCLUDE) vs. Filtered Index vs. SARGable predicates.
--
-- TIP: In SSMS or Azure Data Studio, press Ctrl+M (Include Actual Execution Plan)
-- before running this script to visually inspect every operator!
-- =============================================================================
USE ShopLabDb;
GO

SET STATISTICS IO ON;
SET STATISTICS TIME ON;
GO

-- Clean up any previously created non-clustered indexes so the before/after comparison is reproducible
DROP INDEX IF EXISTS IX_Orders_CustomerId_Status          ON dbo.Orders;
DROP INDEX IF EXISTS IX_Orders_CustomerId_Status_Covering ON dbo.Orders;
DROP INDEX IF EXISTS IX_Orders_PendingOnly                ON dbo.Orders;
DROP INDEX IF EXISTS IX_Orders_OrderDate                  ON dbo.Orders;
DROP INDEX IF EXISTS IX_OrderItems_OrderId                ON dbo.OrderItems;
GO

-- -----------------------------------------------------------------------------
-- EXPERIMENT A: BEFORE INDEXES (Clustered Index Scan)
-- Notice high "logical reads" in Messages tab because SQL Server scans all 15,000 rows.
-- -----------------------------------------------------------------------------
PRINT '=== EXPERIMENT A: No non-clustered index (Clustered Index Scan) ===';
SELECT OrderId, OrderDate, TotalAmount
FROM dbo.Orders
WHERE CustomerId = 42 AND Status = 'Shipped';
GO

-- -----------------------------------------------------------------------------
-- EXPERIMENT B: NON-CLUSTERED INDEX (Index Seek + Key Lookup)
-- Significantly fewer reads, but SQL Server must perform a Key Lookup into the
-- clustered index for OrderDate and TotalAmount.
-- -----------------------------------------------------------------------------
CREATE NONCLUSTERED INDEX IX_Orders_CustomerId_Status
ON dbo.Orders (CustomerId, Status);
GO

PRINT '=== EXPERIMENT B: Narrow Non-Clustered Index (Seek + Key Lookup) ===';
SELECT OrderId, OrderDate, TotalAmount
FROM dbo.Orders
WHERE CustomerId = 42 AND Status = 'Shipped';
GO

-- -----------------------------------------------------------------------------
-- EXPERIMENT C: COVERING INDEX WITH INCLUDE (Pure Index Seek, zero Key Lookups!)
-- OrderDate and TotalAmount are stored at the leaf level via INCLUDE.
-- Logical reads drop to ~2-3 pages!
-- -----------------------------------------------------------------------------
DROP INDEX IX_Orders_CustomerId_Status ON dbo.Orders;

CREATE NONCLUSTERED INDEX IX_Orders_CustomerId_Status_Covering
ON dbo.Orders (CustomerId, Status)
INCLUDE (OrderDate, TotalAmount);
GO

PRINT '=== EXPERIMENT C: Covering Index with INCLUDE (Pure Index Seek) ===';
SELECT OrderId, OrderDate, TotalAmount
FROM dbo.Orders
WHERE CustomerId = 42 AND Status = 'Shipped';
GO

-- -----------------------------------------------------------------------------
-- EXPERIMENT D: FILTERED INDEX FOR ACTIVE QUEUE QUERIES
-- Only ~5% of orders are 'Pending'. A filtered index stores ONLY those rows,
-- making it tiny, fast to maintain, and blazing fast for order-processing workers.
-- -----------------------------------------------------------------------------
CREATE NONCLUSTERED INDEX IX_Orders_PendingOnly
ON dbo.Orders (OrderDate DESC, CustomerId)
INCLUDE (TotalAmount)
WHERE Status = 'Pending';
GO

PRINT '=== EXPERIMENT D: Filtered Index (WHERE Status = ''Pending'') ===';
SELECT TOP (25) OrderId, CustomerId, OrderDate, TotalAmount
FROM dbo.Orders
WHERE Status = 'Pending'
ORDER BY OrderDate DESC;
GO

-- -----------------------------------------------------------------------------
-- EXPERIMENT E: SARGable vs Non-SARGable Predicates
-- Wrapping an indexed column in YEAR(OrderDate) prevents an Index Seek!
-- -----------------------------------------------------------------------------
CREATE NONCLUSTERED INDEX IX_Orders_OrderDate
ON dbo.Orders (OrderDate)
INCLUDE (CustomerId, Status, TotalAmount);

-- Also index FK column OrderItems.OrderId (SQL Server does NOT auto-index FKs!)
CREATE NONCLUSTERED INDEX IX_OrderItems_OrderId
ON dbo.OrderItems (OrderId)
INCLUDE (ProductId, Quantity, UnitPrice);
GO

PRINT '=== EXPERIMENT E1: Non-SARGable predicate YEAR(OrderDate) -> forces Scan ===';
SELECT COUNT(*) AS OrdersIn2026
FROM dbo.Orders
WHERE YEAR(OrderDate) = 2026;

PRINT '=== EXPERIMENT E2: SARGable range predicate -> enables Index Seek ===';
SELECT COUNT(*) AS OrdersIn2026
FROM dbo.Orders
WHERE OrderDate >= '2026-01-01' AND OrderDate < '2027-01-01';
GO

SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO

-- Inspect all non-clustered indexes and their size in pages
SELECT
    OBJECT_NAME(i.object_id) AS TableName,
    i.name                   AS IndexName,
    i.type_desc              AS IndexType,
    i.has_filter             AS IsFiltered,
    i.filter_definition      AS FilterDefinition,
    ps.used_page_count       AS UsedPages
FROM sys.indexes i
JOIN sys.dm_db_partition_stats ps
    ON ps.object_id = i.object_id AND ps.index_id = i.index_id
WHERE i.object_id IN (OBJECT_ID('dbo.Orders'), OBJECT_ID('dbo.OrderItems'))
  AND i.name IS NOT NULL
ORDER BY TableName, i.index_id;
GO
