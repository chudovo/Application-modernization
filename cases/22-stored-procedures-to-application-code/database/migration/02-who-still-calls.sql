-- Step 2, while the new release is running: who still calls the procedures?
-- Two questions with two sources. Run both more than once, over at least one full business cycle
-- (month end, year end): a procedure that is called once a quarter has no row here until that day.

-- a) Calls since the plan of the procedure was cached. The counters are lost on a restart of the server and
--    when the plan leaves the cache, so "no row" is not proof. A row with a recent time is.
SELECT OBJECT_NAME(s.object_id, s.database_id) AS ProcedureName, s.execution_count AS Calls, s.last_execution_time AS LastCall
FROM sys.dm_exec_procedure_stats s
WHERE s.database_id = DB_ID()
  AND OBJECT_NAME(s.object_id, s.database_id) IN ('usp_PlaceOrder', 'usp_GetOrder', 'usp_CancelOrder', 'usp_CancelStaleOrders', 'usp_SalesByDay')
ORDER BY ProcedureName;

-- b) Objects in this database that mention the procedures: other procedures, triggers, views. It does not
--    see SQL Server Agent jobs (msdb.dbo.sysjobsteps), reports, other databases or dynamic SQL.
SELECT OBJECT_NAME(d.referencing_id) AS CalledFrom, d.referenced_entity_name AS ProcedureName
FROM sys.sql_expression_dependencies d
WHERE d.referenced_entity_name IN ('usp_PlaceOrder', 'usp_GetOrder', 'usp_CancelOrder', 'usp_CancelStaleOrders', 'usp_SalesByDay')
  AND OBJECT_NAME(d.referencing_id) NOT IN ('usp_PlaceOrder', 'usp_GetOrder', 'usp_CancelOrder', 'usp_CancelStaleOrders', 'usp_SalesByDay')
ORDER BY CalledFrom;
GO
