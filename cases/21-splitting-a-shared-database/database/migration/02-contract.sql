-- Step 2, on the shared database, when the old applications are gone and both new services run.
-- From here on the two services share a server and nothing else.

-- The foreign key moves from the customers table to the copy. NOT VALID first: the constraint holds for new
-- rows at once, and checking the existing rows afterwards does not block writers.
ALTER TABLE orders ADD CONSTRAINT orders_customer_copy_fkey FOREIGN KEY (customer_id) REFERENCES order_customers (id) NOT VALID;
ALTER TABLE orders VALIDATE CONSTRAINT orders_customer_copy_fkey;
ALTER TABLE orders DROP CONSTRAINT orders_customer_id_fkey;

REVOKE ALL ON orders FROM customers_svc;
