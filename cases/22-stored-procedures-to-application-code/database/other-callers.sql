-- What the application team did not know about: the warehouse system has a procedure of its own in this
-- database, written years ago by somebody else, and it calls usp_CancelOrder when a delivery comes back.
CREATE PROCEDURE dbo.usp_WarehouseReturn @OrderId int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Result int;
    EXEC @Result = dbo.usp_CancelOrder @OrderId;
    RETURN @Result;
END
GO
