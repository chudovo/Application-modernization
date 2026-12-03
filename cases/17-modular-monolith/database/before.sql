-- The monolith: one schema, every table reachable from every line of code.
CREATE SCHEMA shop;

CREATE TABLE shop.products (
    sku   text PRIMARY KEY,
    name  text NOT NULL,
    price numeric(12,2) NOT NULL,
    stock integer NOT NULL CHECK (stock >= 0)
);

CREATE TABLE shop.customers (
    id           text PRIMARY KEY,
    name         text NOT NULL,
    credit_limit numeric(12,2) NOT NULL
);

CREATE TABLE shop.orders (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    customer_id text NOT NULL REFERENCES shop.customers,          -- orders -> billing
    status      text NOT NULL,
    total       numeric(12,2) NOT NULL
);

CREATE TABLE shop.order_lines (
    order_id   bigint NOT NULL REFERENCES shop.orders,
    line       integer NOT NULL,
    sku        text NOT NULL REFERENCES shop.products,            -- orders -> catalog
    quantity   integer NOT NULL CHECK (quantity > 0),
    unit_price numeric(12,2) NOT NULL,
    PRIMARY KEY (order_id, line)
);

CREATE SEQUENCE shop.invoice_numbers;

CREATE TABLE shop.invoices (
    number      text PRIMARY KEY,
    order_id    bigint NOT NULL UNIQUE REFERENCES shop.orders,    -- billing -> orders
    customer_id text NOT NULL REFERENCES shop.customers,
    amount      numeric(12,2) NOT NULL,
    status      text NOT NULL
);

-- Demo data, the same in every version.
INSERT INTO shop.products VALUES ('CHAIR', 'Office chair', 49.90, 10), ('DESK', 'Standing desk', 199.00, 2), ('LAMP', 'Desk lamp', 15.50, 100);
INSERT INTO shop.customers VALUES ('C-1', 'Nordwind GmbH', 5000.00), ('C-2', 'Kleinbetrieb e.K.', 100.00);
