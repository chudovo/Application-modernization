-- Step 7, on the shared database, when the order service has run on its own database for long enough.
-- Until this step the old tables are the way back: sealed, complete up to the moment of the move.

DROP PUBLICATION orders_move;
DROP TABLE orders, order_customers, feed_cursor, move_marker;
