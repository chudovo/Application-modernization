-- Step 3, on the shared database: offer the tables of the order service for logical replication.
-- The server needs wal_level = logical.

-- One row that is changed when writing has stopped (step 5). When the change arrives on the other side,
-- everything written before it has arrived too.
CREATE TABLE move_marker (
    id     int PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    sealed boolean NOT NULL DEFAULT false
);
INSERT INTO move_marker DEFAULT VALUES;

CREATE PUBLICATION orders_move FOR TABLE orders, order_customers, feed_cursor, move_marker;
