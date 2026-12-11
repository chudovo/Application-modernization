-- Step 2 of the move, before any column is touched.
-- The conversion in script 03 is only right for text that the PHP application wrote: UTF-8 bytes in a latin1
-- column. A row written by anything else (an import, a database tool, a report) may hold real latin1, and
-- the conversion would damage such a value at its first umlaut. This query lists those rows: text whose
-- bytes do not survive being read as UTF-8 and written back. It must return nothing.
-- (MariaDB replaces an invalid byte with '?', MySQL returns NULL. The comparison with <=> catches both.)
SELECT 'customers' AS tbl, id, name AS value FROM customers
 WHERE NOT (CAST(CONVERT(CAST(name AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(name AS BINARY))
    OR NOT (CAST(CONVERT(CAST(city AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(city AS BINARY))
    OR NOT (CAST(CONVERT(CAST(email AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(email AS BINARY))
UNION ALL
SELECT 'products', id, name FROM products
 WHERE NOT (CAST(CONVERT(CAST(name AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(name AS BINARY))
    OR NOT (CAST(CONVERT(CAST(sku AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(sku AS BINARY))
UNION ALL
SELECT 'users', id, login FROM users
 WHERE NOT (CAST(CONVERT(CAST(login AS BINARY) USING utf8mb4) AS BINARY) <=> CAST(login AS BINARY));
