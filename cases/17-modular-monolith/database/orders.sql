-- The orders module. customer_id, sku and invoice are values, not foreign keys: the rows they name belong
-- to other modules.
CREATE SCHEMA orders;

CREATE TABLE orders.orders (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    customer_id text NOT NULL,
    status      text NOT NULL,
    total       numeric(12,2) NOT NULL,
    invoice     text
);

CREATE TABLE orders.order_lines (
    order_id   bigint NOT NULL REFERENCES orders.orders,
    line       integer NOT NULL,
    sku        text NOT NULL,
    quantity   integer NOT NULL CHECK (quantity > 0),
    unit_price numeric(12,2) NOT NULL,
    PRIMARY KEY (order_id, line)
);

CREATE INDEX order_lines_sku ON orders.order_lines (sku);

GRANT USAGE ON SCHEMA orders TO orders_module;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA orders TO orders_module;
