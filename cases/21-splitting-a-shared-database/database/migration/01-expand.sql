-- Step 1, on the shared database, while both old applications run.
-- Adds what the new services need and takes nothing away: the old code does not notice.

BEGIN;

-- No customer may change between the snapshot below and the trigger that records changes from then on.
-- Readers are not blocked.
LOCK TABLE customers IN SHARE ROW EXCLUSIVE MODE;

CREATE TABLE customer_changes (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    customer_id  bigint NOT NULL,
    name         text NOT NULL,
    status       text NOT NULL,
    credit_limit numeric(12,2) NOT NULL,
    changed_at   timestamptz NOT NULL DEFAULT now()
);

CREATE FUNCTION customer_changed() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    -- From here to the end of its transaction this writer is the only one. A reader that asks for "id > n"
    -- can then never see change 6 before change 5 is committed. Without the lock it can, and change 5 is lost.
    PERFORM pg_advisory_xact_lock(7321001);
    IF TG_OP = 'DELETE' THEN
        INSERT INTO customer_changes (customer_id, name, status, credit_limit) VALUES (OLD.id, OLD.name, 'deleted', OLD.credit_limit);
    ELSE
        INSERT INTO customer_changes (customer_id, name, status, credit_limit) VALUES (NEW.id, NEW.name, NEW.status, NEW.credit_limit);
    END IF;
    RETURN NULL;
END $$;

-- A trigger, so that the old customer application feeds the new order service too.
CREATE TRIGGER customers_feed AFTER INSERT OR UPDATE OR DELETE ON customers
    FOR EACH ROW EXECUTE FUNCTION customer_changed();

-- The feed starts with every customer as it is now. A reader that starts at 0 gets all of them.
INSERT INTO customer_changes (customer_id, name, status, credit_limit)
SELECT id, name, status, credit_limit FROM customers ORDER BY id;

-- The copy for the order service, filled from the same snapshot, and the position in the feed that matches it.
CREATE TABLE order_customers (
    id           bigint PRIMARY KEY,
    name         text NOT NULL,
    status       text NOT NULL CHECK (status IN ('active', 'blocked', 'deleted')),
    credit_limit numeric(12,2) NOT NULL
);
INSERT INTO order_customers (id, name, status, credit_limit) SELECT id, name, status, credit_limit FROM customers;

CREATE TABLE feed_cursor (
    feed    text PRIMARY KEY,
    last_id bigint NOT NULL
);
INSERT INTO feed_cursor (feed, last_id) SELECT 'customers', coalesce(max(id), 0) FROM customer_changes;

-- Each new service gets a login with rights on its own tables.
GRANT SELECT, INSERT, UPDATE, DELETE ON customers TO customers_svc;
GRANT SELECT, INSERT ON customer_changes TO customers_svc;
GRANT SELECT, INSERT, UPDATE, DELETE ON orders, order_customers TO orders_svc;
GRANT SELECT, UPDATE ON feed_cursor TO orders_svc;

-- For the transitional release of the customer service only: it still puts orders on hold itself, because
-- the old order application does not read the feed. Taken away again in step 2.
GRANT SELECT, UPDATE ON orders TO customers_svc;

COMMIT;
