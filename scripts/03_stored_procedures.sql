-- =============================================================================
-- 03_stored_procedures.sql
-- Demonstrates transactional stored procedures, error handling (TRY/CATCH),
-- concurrency locking, pagination, analytics window functions, and upsert.
-- =============================================================================
USE ShopLabDb;
GO

-- -----------------------------------------------------------------------------
-- SP 1: dbo.usp_CreateOrder
-- Atomically validates customer & product stock, inserts order + item,
-- computes TotalAmount, and returns the created OrderId via OUTPUT parameter.
-- -----------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.usp_CreateOrder
    @CustomerId INT,
    @ProductId  INT,
    @Quantity   INT,
    @Notes      NVARCHAR(250) = NULL,
    @NewOrderId INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Quantity <= 0
    BEGIN
        THROW 50001, 'Quantity must be greater than zero.', 1;
    END

    BEGIN TRY
        BEGIN TRANSACTION;

        IF NOT EXISTS (SELECT 1 FROM dbo.Customers WHERE CustomerId = @CustomerId AND IsActive = 1)
        BEGIN
            THROW 50002, 'Active customer not found.', 1;
        END

        DECLARE @UnitPrice DECIMAL(12,2), @AvailableStock INT;

        -- UPDLOCK + HOLDLOCK prevents concurrent overselling on the same product row
        SELECT
            @UnitPrice = UnitPrice,
            @AvailableStock = StockQuantity
        FROM dbo.Products WITH (UPDLOCK, HOLDLOCK)
        WHERE ProductId = @ProductId AND IsActive = 1;

        IF @UnitPrice IS NULL
        BEGIN
            THROW 50003, 'Active product not found.', 1;
        END

        IF @AvailableStock < @Quantity
        BEGIN
            THROW 50004, 'Insufficient stock available for this product.', 1;
        END

        INSERT INTO dbo.Orders (CustomerId, Status, TotalAmount, Notes)
        VALUES (@CustomerId, 'Pending', @UnitPrice * @Quantity, @Notes);

        SET @NewOrderId = SCOPE_IDENTITY();

        INSERT INTO dbo.OrderItems (OrderId, ProductId, Quantity, UnitPrice)
        VALUES (@NewOrderId, @ProductId, @Quantity, @UnitPrice);

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

-- -----------------------------------------------------------------------------
-- SP 2: dbo.usp_GetCustomerOrdersPaged
-- Dynamic search with pagination and total count using COUNT(*) OVER().
-- Uses OPTION (RECOMPILE) to avoid parameter sniffing on optional filters.
-- -----------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.usp_GetCustomerOrdersPaged
    @CustomerId INT          = NULL,
    @Status     VARCHAR(20)  = NULL,
    @FromDate   DATETIME2(0) = NULL,
    @PageNumber INT          = 1,
    @PageSize   INT          = 20
AS
BEGIN
    SET NOCOUNT ON;

    IF @PageNumber < 1 SET @PageNumber = 1;
    IF @PageSize < 1 OR @PageSize > 100 SET @PageSize = 20;

    SELECT
        o.OrderId,
        o.CustomerId,
        c.FullName,
        o.OrderDate,
        o.Status,
        o.TotalAmount,
        COUNT(*) OVER () AS TotalMatchingRows
    FROM dbo.Orders o
    JOIN dbo.Customers c ON c.CustomerId = o.CustomerId
    WHERE (@CustomerId IS NULL OR o.CustomerId = @CustomerId)
      AND (@Status     IS NULL OR o.Status     = @Status)
      AND (@FromDate   IS NULL OR o.OrderDate >= @FromDate)
    ORDER BY o.OrderDate DESC, o.OrderId DESC
    OFFSET (@PageNumber - 1) * @PageSize ROWS
    FETCH NEXT @PageSize ROWS ONLY
    OPTION (RECOMPILE);
END
GO

-- -----------------------------------------------------------------------------
-- SP 3: dbo.usp_GetMonthlySalesSummary
-- Analytical reporting with CTEs and Window Functions (running total & MoM growth).
-- -----------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.usp_GetMonthlySalesSummary
    @TopMonths INT = 12
AS
BEGIN
    SET NOCOUNT ON;

    ;WITH Monthly AS (
        SELECT
            DATEFROMPARTS(YEAR(OrderDate), MONTH(OrderDate), 1) AS SalesMonth,
            COUNT(*)          AS OrderCount,
            SUM(TotalAmount)  AS MonthlyRevenue
        FROM dbo.Orders
        WHERE Status <> 'Cancelled'
        GROUP BY DATEFROMPARTS(YEAR(OrderDate), MONTH(OrderDate), 1)
    )
    SELECT TOP (@TopMonths)
        SalesMonth,
        OrderCount,
        MonthlyRevenue,
        SUM(MonthlyRevenue) OVER (ORDER BY SalesMonth ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS RunningTotalRevenue,
        LAG(MonthlyRevenue) OVER (ORDER BY SalesMonth) AS PreviousMonthRevenue,
        CAST(
            CASE
                WHEN LAG(MonthlyRevenue) OVER (ORDER BY SalesMonth) IS NULL THEN NULL
                WHEN LAG(MonthlyRevenue) OVER (ORDER BY SalesMonth) = 0    THEN NULL
                ELSE ((MonthlyRevenue - LAG(MonthlyRevenue) OVER (ORDER BY SalesMonth))
                      / LAG(MonthlyRevenue) OVER (ORDER BY SalesMonth)) * 100.0
            END AS DECIMAL(8,2)
        ) AS MoMGrowthPercent
    FROM Monthly
    ORDER BY SalesMonth DESC;
END
GO

-- -----------------------------------------------------------------------------
-- SP 4: dbo.usp_UpsertProduct
-- Safe atomic upsert pattern (UPDATE first with UPDLOCK/HOLDLOCK, else INSERT).
-- -----------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.usp_UpsertProduct
    @Sku           VARCHAR(20),
    @ProductName   NVARCHAR(120),
    @Category      NVARCHAR(60),
    @UnitPrice     DECIMAL(12,2),
    @StockQuantity INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    UPDATE dbo.Products WITH (UPDLOCK, HOLDLOCK)
    SET
        ProductName   = @ProductName,
        Category      = @Category,
        UnitPrice     = @UnitPrice,
        StockQuantity = @StockQuantity,
        UpdatedAtUtc  = SYSUTCDATETIME()
    WHERE Sku = @Sku;

    IF @@ROWCOUNT = 0
    BEGIN
        INSERT INTO dbo.Products (Sku, ProductName, Category, UnitPrice, StockQuantity)
        VALUES (@Sku, @ProductName, @Category, @UnitPrice, @StockQuantity);
    END

    COMMIT TRANSACTION;
END
GO

PRINT 'Stored procedures created successfully.';
GO
