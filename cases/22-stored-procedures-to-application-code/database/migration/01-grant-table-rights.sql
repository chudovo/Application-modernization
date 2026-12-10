-- Step 1, before the first release with logic in code.
-- The procedures were the security boundary: the application could EXECUTE five procedures and touch no table.
-- Code that sends its own statements needs rights on tables. They are granted as narrowly as the statements
-- allow: no DELETE anywhere, and of a product only the stock can be changed, not the price.
GRANT SELECT ON dbo.Customers TO shop_app;
GRANT SELECT ON dbo.Products TO shop_app;
GRANT UPDATE (Stock) ON dbo.Products TO shop_app;
GRANT SELECT, INSERT ON dbo.Orders TO shop_app;
GRANT UPDATE (Status) ON dbo.Orders TO shop_app;
GRANT SELECT, INSERT ON dbo.OrderLines TO shop_app;
GRANT SELECT, INSERT, UPDATE ON dbo.OrderNumbers TO shop_app;
GO
