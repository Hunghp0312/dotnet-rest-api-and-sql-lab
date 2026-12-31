-- =============================================================================
-- 02_seed_sample_data.sql
-- Populates ShopLabDb with realistic volume (500 customers, 100 products,
-- 15,000 orders, 30,000 order items) using fast set-based tally generation.
-- =============================================================================
USE ShopLabDb;
GO
SET NOCOUNT ON;

-- 1. Seed 500 Customers
;WITH N AS (
    SELECT TOP (500) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT INTO dbo.Customers (FullName, Email, Country, Tier, CreatedAtUtc)
SELECT
    CONCAT(N'Customer ', n),
    CONCAT(N'customer', n, N'@shoplab.example'),
    CASE (n % 5)
        WHEN 0 THEN N'Vietnam'
        WHEN 1 THEN N'United States'
        WHEN 2 THEN N'Singapore'
        WHEN 3 THEN N'Germany'
        ELSE N'Japan'
    END,
    CASE (n % 4)
        WHEN 0 THEN 'Platinum'
        WHEN 1 THEN 'Gold'
        WHEN 2 THEN 'Silver'
        ELSE 'Standard'
    END,
    DATEADD(DAY, -(n % 365), SYSUTCDATETIME())
FROM N;

-- 2. Seed 100 Products
;WITH N AS (
    SELECT TOP (100) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects
)
INSERT INTO dbo.Products (Sku, ProductName, Category, UnitPrice, StockQuantity)
SELECT
    CONCAT('PRD-', RIGHT('0000' + CAST(n AS VARCHAR(4)), 4)),
    CONCAT(N'Tech Product #', n),
    CASE (n % 5)
        WHEN 0 THEN N'Peripherals'
        WHEN 1 THEN N'Displays'
        WHEN 2 THEN N'Storage'
        WHEN 3 THEN N'Audio'
        ELSE N'Networking'
    END,
    CAST(19.99 + ((n * 17) % 480) AS DECIMAL(12,2)),
    5000 -- generous stock for sample orders
FROM N;

-- 3. Seed 15,000 Orders spanning the last 730 days
-- Intentionally keep ~5% as 'Pending' so the filtered index experiment is realistic.
;WITH N AS (
    SELECT TOP (15000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT INTO dbo.Orders (CustomerId, OrderDate, Status, TotalAmount, Notes)
SELECT
    ((n - 1) % 500) + 1,
    DATEADD(HOUR, -(n % 17520), SYSUTCDATETIME()),
    CASE
        WHEN n % 20 = 0 THEN 'Pending'
        WHEN n % 10 = 0 THEN 'Cancelled'
        WHEN n % 4  = 0 THEN 'Confirmed'
        ELSE 'Shipped'
    END,
    0,
    CONCAT(N'Seeded order #', n)
FROM N;

-- 4. Seed 30,000 OrderItems (2 line items per order)
INSERT INTO dbo.OrderItems (OrderId, ProductId, Quantity, UnitPrice)
SELECT
    o.OrderId,
    ((o.OrderId + slot.s * 13) % 100) + 1 AS ProductId,
    ((o.OrderId + slot.s) % 4) + 1        AS Quantity,
    p.UnitPrice
FROM dbo.Orders o
CROSS APPLY (VALUES (1), (2)) AS slot(s)
JOIN dbo.Products p ON p.ProductId = ((o.OrderId + slot.s * 13) % 100) + 1;

-- 5. Update Orders.TotalAmount from OrderItems
;WITH Totals AS (
    SELECT OrderId, SUM(Quantity * UnitPrice) AS ComputedTotal
    FROM dbo.OrderItems
    GROUP BY OrderId
)
UPDATE o
SET o.TotalAmount = t.ComputedTotal
FROM dbo.Orders o
JOIN Totals t ON t.OrderId = o.OrderId;

PRINT 'Sample data seeded successfully.';
SELECT
    (SELECT COUNT(*) FROM dbo.Customers)  AS CustomersCount,
    (SELECT COUNT(*) FROM dbo.Products)   AS ProductsCount,
    (SELECT COUNT(*) FROM dbo.Orders)     AS OrdersCount,
    (SELECT COUNT(*) FROM dbo.OrderItems) AS OrderItemsCount;
GO
