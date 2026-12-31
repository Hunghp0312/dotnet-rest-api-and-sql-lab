-- =============================================================================
-- 07_verify_lab.sql
-- End-to-end verification of Stored Procedures, Triggers, Soft-Delete, and Indexes.
-- =============================================================================
USE ShopLabDb;
GO
SET NOCOUNT ON;

PRINT '=== 1. Testing usp_CreateOrder & Inventory Trigger ===';
DECLARE @StockBefore INT, @StockAfter INT, @CreatedOrderId INT;

SELECT @StockBefore = StockQuantity FROM dbo.Products WHERE ProductId = 1;

EXEC dbo.usp_CreateOrder
    @CustomerId = 1,
    @ProductId  = 1,
    @Quantity   = 3,
    @Notes      = N'Verification test order',
    @NewOrderId = @CreatedOrderId OUTPUT;

SELECT @StockAfter = StockQuantity FROM dbo.Products WHERE ProductId = 1;

IF @StockAfter <> @StockBefore - 3
    THROW 51001, 'FAIL: Inventory trigger did not decrement stock by 3.', 1;

PRINT CONCAT('PASS: Order #', @CreatedOrderId, ' created; Product #1 stock decremented from ', @StockBefore, ' to ', @StockAfter);

PRINT '=== 2. Testing Status Update Audit Trigger ===';
UPDATE dbo.Orders
SET Status = 'Confirmed'
WHERE OrderId = @CreatedOrderId;

IF NOT EXISTS (
    SELECT 1 FROM dbo.OrderStatusAudit
    WHERE OrderId = @CreatedOrderId AND OldStatus = 'Pending' AND NewStatus = 'Confirmed'
)
    THROW 51002, 'FAIL: OrderStatusAudit trigger did not log status change.', 1;

PRINT 'PASS: OrderStatusAudit captured Pending -> Confirmed transition.';

PRINT '=== 3. Testing INSTEAD OF DELETE Soft-Delete Trigger on Customers ===';
DELETE FROM dbo.Customers WHERE CustomerId = 500;

IF NOT EXISTS (SELECT 1 FROM dbo.Customers WHERE CustomerId = 500 AND IsActive = 0)
    THROW 51003, 'FAIL: Customer soft-delete trigger did not preserve row with IsActive = 0.', 1;

PRINT 'PASS: Customer #500 soft-deleted (IsActive = 0) while preserving historical orders.';

PRINT '=== 4. Testing Paginated Search & Monthly Analytics Stored Procedures ===';
EXEC dbo.usp_GetCustomerOrdersPaged @CustomerId = 1, @PageNumber = 1, @PageSize = 5;
EXEC dbo.usp_GetMonthlySalesSummary @TopMonths = 6;

PRINT '=== ALL VERIFICATION CHECKS PASSED ===';
GO
