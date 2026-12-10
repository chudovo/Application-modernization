-- Step 3, the last one: the procedures go.
-- DROP PROCEDURE does not check who calls the procedure. A caller that is still there keeps compiling and
-- fails with error 2812 on the night it runs. So this script looks first and refuses.
IF EXISTS (
    SELECT 1 FROM sys.sql_expression_dependencies d
    WHERE d.referenced_entity_name IN ('usp_PlaceOrder', 'usp_GetOrder', 'usp_CancelOrder', 'usp_CancelStaleOrders', 'usp_SalesByDay')
      AND OBJECT_NAME(d.referencing_id) NOT IN ('usp_PlaceOrder', 'usp_GetOrder', 'usp_CancelOrder', 'usp_CancelStaleOrders', 'usp_SalesByDay'))
    THROW 50001, 'Another object in this database still calls one of the order procedures. See 02-who-still-calls.sql.', 1;

-- Same batch on purpose: after THROW nothing below is executed, whatever tool runs the script.
-- The procedures that call other procedures go first.
DROP PROCEDURE dbo.usp_CancelStaleOrders;
DROP PROCEDURE dbo.usp_CancelOrder;
DROP PROCEDURE dbo.usp_PlaceOrder;
DROP PROCEDURE dbo.usp_GetOrder;
DROP PROCEDURE dbo.usp_SalesByDay;
DROP TYPE dbo.OrderLineList;
GO
