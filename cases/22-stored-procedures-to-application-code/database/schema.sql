-- The shop database. The tables are the same before and after the migration: only the place of the logic changes.
CREATE TABLE dbo.Customers (
    Id              int            NOT NULL PRIMARY KEY,
    Name            nvarchar(100)  NOT NULL,
    Country         char(2)        NOT NULL,
    Status          varchar(10)    NOT NULL,          -- 'active' or 'blocked'
    CreditLimit     decimal(12, 2) NOT NULL,
    DiscountPercent decimal(5, 2)  NULL
);
GO
CREATE TABLE dbo.Products (
    Id         int IDENTITY   NOT NULL PRIMARY KEY,
    Sku        varchar(20)    NOT NULL UNIQUE,
    Name       nvarchar(100)  NOT NULL,
    UnitPrice  decimal(12, 2) NOT NULL,
    TaxPercent decimal(5, 2)  NOT NULL,
    Stock      int            NOT NULL
);
GO
CREATE TABLE dbo.Orders (
    Id         int IDENTITY   NOT NULL PRIMARY KEY,
    Number     varchar(20)    NOT NULL,
    CustomerId int            NOT NULL REFERENCES dbo.Customers (Id),
    Reference  varchar(20)    NULL,
    Status     varchar(10)    NOT NULL,               -- 'open' or 'cancelled'
    Net        decimal(12, 2) NOT NULL,
    Tax        decimal(12, 2) NOT NULL,
    Total      decimal(12, 2) NOT NULL,
    CreatedAt  datetime       NOT NULL                -- local time of the database server, as GETDATE() returns it
);
GO
CREATE INDEX IX_Orders_Customer ON dbo.Orders (CustomerId, Status) INCLUDE (Total);
GO
CREATE TABLE dbo.OrderLines (
    OrderId         int            NOT NULL REFERENCES dbo.Orders (Id),
    LineNumber      int            NOT NULL,
    ProductId       int            NOT NULL REFERENCES dbo.Products (Id),
    Quantity        int            NOT NULL,
    UnitPrice       decimal(12, 2) NOT NULL,
    DiscountPercent decimal(5, 2)  NOT NULL,
    Net             decimal(12, 2) NOT NULL,
    Tax             decimal(12, 2) NOT NULL,
    PRIMARY KEY (OrderId, LineNumber)
);
GO
-- One counter per year for the order numbers: SO-2026-000001, SO-2026-000002, ...
CREATE TABLE dbo.OrderNumbers (
    Year       int NOT NULL PRIMARY KEY,
    LastNumber int NOT NULL
);
GO
INSERT INTO dbo.OrderNumbers (Year, LastNumber) VALUES (YEAR(GETDATE()), 0);
GO
-- The login of the application. Created once per server, then a user in this database.
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'shop_app')
    CREATE LOGIN shop_app WITH PASSWORD = 'Shop_app_local_1', CHECK_POLICY = OFF;
GO
CREATE USER shop_app FOR LOGIN shop_app;
GO
