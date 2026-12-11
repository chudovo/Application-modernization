-- Under latin1 the unique keys compared the stored bytes almost one by one. Under utf8mb4_unicode_ci
-- "müller@example.de" and "muller@example.de" are the same value, and the ALTER TABLE below would stop
-- with a duplicate key halfway through the list of tables. This query lists such pairs. It must return nothing.
SELECT 'customers.email' AS col, MIN(id) AS first_id, MAX(id) AS second_id, COUNT(*) AS n
  FROM customers
 GROUP BY CONVERT(CAST(email AS BINARY) USING utf8mb4) COLLATE utf8mb4_unicode_ci
HAVING COUNT(*) > 1
UNION ALL
SELECT 'products.sku', MIN(id), MAX(id), COUNT(*)
  FROM products
 GROUP BY CONVERT(CAST(sku AS BINARY) USING utf8mb4) COLLATE utf8mb4_unicode_ci
HAVING COUNT(*) > 1
UNION ALL
SELECT 'users.login', MIN(id), MAX(id), COUNT(*)
  FROM users
 GROUP BY CONVERT(CAST(login AS BINARY) USING utf8mb4) COLLATE utf8mb4_unicode_ci
HAVING COUNT(*) > 1;
