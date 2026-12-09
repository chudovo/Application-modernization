-- Step 4, on the new database of the order service, after roles.sql and orders.sql.
-- Copies the tables and then follows every change. The order service keeps running on the old database.
-- Run with psql -v publisher="host=... dbname=... user=... password=..."

CREATE TABLE move_marker (
    id     int PRIMARY KEY,
    sealed boolean NOT NULL
);

-- orders.sql starts the feed at 0. The real position comes with the copy.
DELETE FROM feed_cursor;

CREATE SUBSCRIPTION orders_move CONNECTION :'publisher' PUBLICATION orders_move;
