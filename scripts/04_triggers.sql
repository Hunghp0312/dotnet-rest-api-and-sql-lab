-- =============================================================================
-- 04_triggers.sql
-- Demonstrates set-based AFTER UPDATE, AFTER INSERT/DELETE, and INSTEAD OF DELETE
-- triggers following SQL Server best practices (safe for multi-row operations).
-- =============================================================================
USE ShopLabDb;
GO

-- -----------------------------------------------------------------------------
-- Trigger 1: AFTER UPDATE on dbo.Orders
-- Logs every order status transition into dbo.OrderStatusAudit (multi-row safe).
-- -----------------------------------------------------------------------------
CREATE OR ALTER TRIGGER dbo.trg_Orders_AuditStatusChange
ON dbo.Orders
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT UPDATE(Status)
        RETURN;

    INSERT INTO dbo.OrderStatusAudit (OrderId, OldStatus, NewStatus)
    SELECT
        i.OrderId,
        d.Status AS OldStatus,
        i.Status AS NewStatus
    FROM inserted i
    JOIN deleted  d ON d.OrderId = i.OrderId
    WHERE i.Status <> d.Status;
END
GO

-- -----------------------------------------------------------------------------
-- Trigger 2: AFTER INSERT, DELETE on dbo.OrderItems
-- Automatically deducts stock on insert and restores stock on delete,
-- writing an audit record into dbo.StockAdjustmentLog.
-- -----------------------------------------------------------------------------
CREATE OR ALTER TRIGGER dbo.trg_OrderItems_AdjustInventory
ON dbo.OrderItems
AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    -- Aggregate net quantity changes per product (handles multi-row inserts/deletes)
    ;WITH NetChanges AS (
        SELECT ProductId, -SUM(Quantity) AS QtyDelta FROM inserted GROUP BY ProductId
        UNION ALL
        SELECT ProductId,  SUM(Quantity) AS QtyDelta FROM deleted  GROUP BY ProductId
    ),
    Aggregated AS (
        SELECT ProductId, SUM(QtyDelta) AS TotalDelta
        FROM NetChanges
        GROUP BY ProductId
    )
    UPDATE p
    SET
        p.StockQuantity = p.StockQuantity + a.TotalDelta,
        p.UpdatedAtUtc  = SYSUTCDATETIME()
    FROM dbo.Products p
    JOIN Aggregated a ON a.ProductId = p.ProductId;

    -- Log deductions from inserted rows
    INSERT INTO dbo.StockAdjustmentLog (ProductId, OrderId, QuantityDelta, Reason)
    SELECT i.ProductId, i.OrderId, -i.Quantity, N'Order item inserted'
    FROM inserted i;

    -- Log restorations from deleted rows
    INSERT INTO dbo.StockAdjustmentLog (ProductId, OrderId, QuantityDelta, Reason)
    SELECT d.ProductId, d.OrderId, d.Quantity, N'Order item removed'
    FROM deleted d;
END
GO

-- -----------------------------------------------------------------------------
-- Trigger 3: INSTEAD OF DELETE on dbo.Customers
-- Prevents hard-deleting customer rows (which preserves referential integrity
-- with historical Orders) and performs a soft-delete by setting IsActive = 0.
-- -----------------------------------------------------------------------------
CREATE OR ALTER TRIGGER dbo.trg_Customers_SoftDelete
ON dbo.Customers
INSTEAD OF DELETE
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE c
    SET c.IsActive = 0
    FROM dbo.Customers c
    JOIN deleted d ON d.CustomerId = c.CustomerId;
END
GO

PRINT 'Triggers created successfully.';
GO
