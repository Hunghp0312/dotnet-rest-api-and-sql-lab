-- =============================================================================
-- 01_create_database_and_schema.sql
-- Creates ShopLabDb with normalized tables, constraints, keys, and audit tables.
-- =============================================================================
USE master;
GO

IF DB_ID(N'ShopLabDb') IS NOT NULL
BEGIN
    ALTER DATABASE ShopLabDb SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE ShopLabDb;
END
GO

CREATE DATABASE ShopLabDb;
GO

USE ShopLabDb;
GO

-- 1. Customers
CREATE TABLE dbo.Customers
(
    CustomerId    INT            IDENTITY(1,1) NOT NULL CONSTRAINT PK_Customers PRIMARY KEY CLUSTERED,
    FullName      NVARCHAR(120)  NOT NULL,
    Email         NVARCHAR(254)  NOT NULL CONSTRAINT UQ_Customers_Email UNIQUE,
    Country       NVARCHAR(60)   NOT NULL,
    Tier          VARCHAR(20)    NOT NULL CONSTRAINT DF_Customers_Tier DEFAULT ('Standard')
                                 CONSTRAINT CK_Customers_Tier CHECK (Tier IN ('Standard', 'Silver', 'Gold', 'Platinum')),
    IsActive      BIT            NOT NULL CONSTRAINT DF_Customers_IsActive DEFAULT (1),
    CreatedAtUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_Customers_CreatedAt DEFAULT (SYSUTCDATETIME())
);
GO

-- 2. Products
CREATE TABLE dbo.Products
(
    ProductId     INT            IDENTITY(1,1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY CLUSTERED,
    Sku           VARCHAR(20)    NOT NULL CONSTRAINT UQ_Products_Sku UNIQUE,
    ProductName   NVARCHAR(120)  NOT NULL,
    Category      NVARCHAR(60)   NOT NULL,
    UnitPrice     DECIMAL(12,2)  NOT NULL CONSTRAINT CK_Products_UnitPrice CHECK (UnitPrice > 0),
    StockQuantity INT            NOT NULL CONSTRAINT CK_Products_Stock CHECK (StockQuantity >= 0),
    IsActive      BIT            NOT NULL CONSTRAINT DF_Products_IsActive DEFAULT (1),
    UpdatedAtUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_Products_UpdatedAt DEFAULT (SYSUTCDATETIME())
);
GO

-- 3. Orders
CREATE TABLE dbo.Orders
(
    OrderId       INT            IDENTITY(1,1) NOT NULL CONSTRAINT PK_Orders PRIMARY KEY CLUSTERED,
    CustomerId    INT            NOT NULL CONSTRAINT FK_Orders_Customers FOREIGN KEY REFERENCES dbo.Customers(CustomerId),
    OrderDate     DATETIME2(0)   NOT NULL CONSTRAINT DF_Orders_OrderDate DEFAULT (SYSUTCDATETIME()),
    Status        VARCHAR(20)    NOT NULL CONSTRAINT DF_Orders_Status DEFAULT ('Pending')
                                 CONSTRAINT CK_Orders_Status CHECK (Status IN ('Pending', 'Confirmed', 'Shipped', 'Cancelled')),
    TotalAmount   DECIMAL(14,2)  NOT NULL CONSTRAINT DF_Orders_TotalAmount DEFAULT (0),
    Notes         NVARCHAR(250)  NULL
);
GO

-- 4. OrderItems
CREATE TABLE dbo.OrderItems
(
    OrderItemId   INT            IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrderItems PRIMARY KEY CLUSTERED,
    OrderId       INT            NOT NULL CONSTRAINT FK_OrderItems_Orders FOREIGN KEY REFERENCES dbo.Orders(OrderId),
    ProductId     INT            NOT NULL CONSTRAINT FK_OrderItems_Products FOREIGN KEY REFERENCES dbo.Products(ProductId),
    Quantity      INT            NOT NULL CONSTRAINT CK_OrderItems_Quantity CHECK (Quantity > 0),
    UnitPrice     DECIMAL(12,2)  NOT NULL CONSTRAINT CK_OrderItems_UnitPrice CHECK (UnitPrice > 0)
);
GO

-- 5. Audit log for Order Status changes (populated by trigger)
CREATE TABLE dbo.OrderStatusAudit
(
    AuditId       BIGINT         IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrderStatusAudit PRIMARY KEY CLUSTERED,
    OrderId       INT            NOT NULL,
    OldStatus     VARCHAR(20)    NOT NULL,
    NewStatus     VARCHAR(20)    NOT NULL,
    ChangedBy     NVARCHAR(128)  NOT NULL CONSTRAINT DF_OrderStatusAudit_ChangedBy DEFAULT (ORIGINAL_LOGIN()),
    ChangedAtUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_OrderStatusAudit_ChangedAt DEFAULT (SYSUTCDATETIME())
);
GO

-- 6. Audit log for Stock Adjustments (populated by trigger)
CREATE TABLE dbo.StockAdjustmentLog
(
    LogId         BIGINT         IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockAdjustmentLog PRIMARY KEY CLUSTERED,
    ProductId     INT            NOT NULL,
    OrderId       INT            NOT NULL,
    QuantityDelta INT            NOT NULL,
    Reason        NVARCHAR(100)  NOT NULL,
    LoggedAtUtc   DATETIME2(0)   NOT NULL CONSTRAINT DF_StockAdjustmentLog_LoggedAt DEFAULT (SYSUTCDATETIME())
);
GO

PRINT 'ShopLabDb schema created successfully.';
GO
