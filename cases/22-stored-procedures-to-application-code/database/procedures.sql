-- The business logic of the shop as it has lived for years: in stored procedures.
-- The application calls them and maps the return codes:
--   0 ok, 1 not found, 2 customer blocked / order already cancelled, 3 unknown product,
--   4 not enough stock, 5 credit limit, 6 no lines.
CREATE TYPE dbo.OrderLineList AS TABLE (
    LineNumber int         NOT NULL PRIMARY KEY,
    Sku        varchar(20) NOT NULL,
    Quantity   int         NOT NULL
);
GO
CREATE PROCEDURE dbo.usp_PlaceOrder
    @CustomerId int,
    @Reference  varchar(20),
    @Lines      dbo.OrderLineList READONLY,
    @OrderId    int OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @LineCount int = (SELECT COUNT(*) FROM @Lines);
    IF @LineCount = 0 RETURN 6;

    DECLARE @Status varchar(10), @Country char(2), @Limit decimal(12, 2), @CustomerDiscount decimal(5, 2);

    BEGIN TRANSACTION;

    SELECT @Status = Status, @Country = Country, @Limit = CreditLimit, @CustomerDiscount = DiscountPercent
    FROM dbo.Customers WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @CustomerId;

    IF @@ROWCOUNT = 0       BEGIN ROLLBACK; RETURN 1; END
    IF @Status = 'blocked'  BEGIN ROLLBACK; RETURN 2; END

    IF EXISTS (SELECT 1 FROM @Lines l LEFT JOIN dbo.Products p ON p.Sku = l.Sku WHERE p.Id IS NULL)
    BEGIN ROLLBACK; RETURN 3; END

    DECLARE @Priced TABLE (
        LineNumber int PRIMARY KEY, ProductId int, Quantity int, UnitPrice decimal(12, 2),
        DiscountPercent decimal(5, 2), Net decimal(12, 2), Tax decimal(12, 2));

    -- Volume discount: 5 % from 10 pieces, 10 % from 50. The customer's own discount wins if it is larger.
    INSERT INTO @Priced (LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax)
    SELECT l.LineNumber, p.Id, l.Quantity, p.UnitPrice, d.Pct,
           ROUND(l.Quantity * p.UnitPrice * (100 - d.Pct) / 100, 2), 0
    FROM @Lines l
    JOIN dbo.Products p ON p.Sku = l.Sku
    CROSS APPLY (SELECT CASE WHEN l.Quantity >= 50 THEN 10.00 WHEN l.Quantity >= 10 THEN 5.00 ELSE 0.00 END AS Pct) v
    CROSS APPLY (SELECT CASE WHEN @CustomerDiscount > v.Pct THEN @CustomerDiscount ELSE v.Pct END AS Pct) d;

    -- Domestic customers pay tax, export is tax free.
    IF @Country = 'DE'
        UPDATE pr SET Tax = ROUND(pr.Net * p.TaxPercent / 100, 2)
        FROM @Priced pr JOIN dbo.Products p ON p.Id = pr.ProductId;

    DECLARE @Net decimal(12, 2), @Tax decimal(12, 2), @Total decimal(12, 2), @Open decimal(12, 2);
    SELECT @Net = SUM(Net), @Tax = SUM(Tax) FROM @Priced;
    SET @Total = @Net + @Tax;

    SELECT @Open = SUM(Total) FROM dbo.Orders WHERE CustomerId = @CustomerId AND Status = 'open';
    IF @Open + @Total > @Limit BEGIN ROLLBACK; RETURN 5; END

    UPDATE p SET Stock = p.Stock - pr.Quantity
    FROM dbo.Products p JOIN @Priced pr ON pr.ProductId = p.Id
    WHERE p.Stock >= pr.Quantity;
    IF @@ROWCOUNT <> @LineCount BEGIN ROLLBACK; RETURN 4; END

    DECLARE @Now datetime = GETDATE(), @Number int;
    UPDATE dbo.OrderNumbers SET @Number = LastNumber = LastNumber + 1 WHERE Year = YEAR(@Now);
    IF @@ROWCOUNT = 0
    BEGIN
        INSERT INTO dbo.OrderNumbers (Year, LastNumber) VALUES (YEAR(@Now), 1);
        SET @Number = 1;
    END

    INSERT INTO dbo.Orders (Number, CustomerId, Reference, Status, Net, Tax, Total, CreatedAt)
    VALUES ('SO-' + CAST(YEAR(@Now) AS varchar(4)) + '-' + RIGHT('000000' + CAST(@Number AS varchar(10)), 6),
            @CustomerId, @Reference, 'open', @Net, @Tax, @Total, @Now);
    SET @OrderId = SCOPE_IDENTITY();

    INSERT INTO dbo.OrderLines (OrderId, LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax)
    SELECT @OrderId, LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax FROM @Priced;

    COMMIT;
    RETURN 0;
END
GO
CREATE PROCEDURE dbo.usp_GetOrder @OrderId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT Id, Number, CustomerId, Reference, Status, Net, Tax, Total, CreatedAt FROM dbo.Orders WHERE Id = @OrderId;
    SELECT l.LineNumber, p.Sku, l.Quantity, l.UnitPrice, l.DiscountPercent, l.Net, l.Tax
    FROM dbo.OrderLines l JOIN dbo.Products p ON p.Id = l.ProductId
    WHERE l.OrderId = @OrderId ORDER BY l.LineNumber;
END
GO
CREATE PROCEDURE dbo.usp_CancelOrder @OrderId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    UPDATE dbo.Orders SET Status = 'cancelled' WHERE Id = @OrderId AND Status = 'open';
    IF @@ROWCOUNT = 0
    BEGIN
        ROLLBACK;
        IF EXISTS (SELECT 1 FROM dbo.Orders WHERE Id = @OrderId) RETURN 2;
        RETURN 1;
    END

    UPDATE p SET Stock = p.Stock + l.Quantity
    FROM dbo.Products p JOIN dbo.OrderLines l ON l.ProductId = p.Id
    WHERE l.OrderId = @OrderId;

    COMMIT;
    RETURN 0;
END
GO
-- Started every night by a SQL Server Agent job, not by the application.
CREATE PROCEDURE dbo.usp_CancelStaleOrders @Days int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Id int, @Result int, @Cancelled int = 0;
    DECLARE stale CURSOR LOCAL FAST_FORWARD FOR
        SELECT Id FROM dbo.Orders WHERE Status = 'open' AND CreatedAt < DATEADD(day, -@Days, GETDATE());
    OPEN stale;
    FETCH NEXT FROM stale INTO @Id;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC @Result = dbo.usp_CancelOrder @Id;
        IF @Result = 0 SET @Cancelled += 1;
        FETCH NEXT FROM stale INTO @Id;
    END
    CLOSE stale; DEALLOCATE stale;
    RETURN @Cancelled;
END
GO
CREATE PROCEDURE dbo.usp_SalesByDay @From date, @To date
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(o.CreatedAt AS date) AS Day, COUNT(*) AS Orders, SUM(o.Total) AS Total, AVG(q.Pieces) AS AveragePieces
    FROM dbo.Orders o
    JOIN (SELECT OrderId, SUM(Quantity) AS Pieces FROM dbo.OrderLines GROUP BY OrderId) q ON q.OrderId = o.Id
    WHERE o.Status <> 'cancelled' AND o.CreatedAt >= @From AND o.CreatedAt < DATEADD(day, 1, @To)
    GROUP BY CAST(o.CreatedAt AS date)
    ORDER BY Day;
END
GO
-- The application may execute the procedures and nothing else: it has no right on any table.
GRANT EXECUTE ON dbo.usp_PlaceOrder        TO shop_app;
GRANT EXECUTE ON dbo.usp_GetOrder          TO shop_app;
GRANT EXECUTE ON dbo.usp_CancelOrder       TO shop_app;
GRANT EXECUTE ON dbo.usp_CancelStaleOrders TO shop_app;
GRANT EXECUTE ON dbo.usp_SalesByDay        TO shop_app;
GRANT EXECUTE ON TYPE::dbo.OrderLineList   TO shop_app;
GO
