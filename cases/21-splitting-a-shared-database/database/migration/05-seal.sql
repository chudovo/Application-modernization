-- Step 5, on the shared database: the moment of the move. Nothing may be written to the old tables after it.

BEGIN;

-- Waits for transactions that are still writing, and holds back new ones until the rights are gone.
LOCK TABLE orders, order_customers, feed_cursor IN SHARE ROW EXCLUSIVE MODE;

-- An instance of the order service that was forgotten and still points here now gets an error for every write.
-- Without this line it would get "201 Created" for orders that nobody will ever see again.
REVOKE INSERT, UPDATE, DELETE ON orders, order_customers, feed_cursor FROM orders_svc;

UPDATE move_marker SET sealed = true;

COMMIT;
