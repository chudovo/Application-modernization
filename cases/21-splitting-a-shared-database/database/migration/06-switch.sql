-- Step 6, on the new database, when "SELECT sealed FROM move_marker" answers true there.
-- After it the order service is started with the new connection string.

-- Logical replication copies rows, not the state of sequences. Without this line the first new order
-- asks for id 1 and fails with "duplicate key".
SELECT setval(pg_get_serial_sequence('orders', 'id'), (SELECT coalesce(max(id), 0) + 1 FROM orders), false);

DROP SUBSCRIPTION orders_move;
DROP TABLE move_marker;
