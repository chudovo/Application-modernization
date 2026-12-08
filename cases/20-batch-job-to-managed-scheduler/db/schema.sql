-- The tables as the shop and the nightly job have used them for years.
CREATE TABLE customers (
    id   integer PRIMARY KEY,
    name text NOT NULL
);

CREATE TABLE invoices (
    id          serial PRIMARY KEY,
    number      text NOT NULL UNIQUE,          -- 2026-000042, one series per year, no gaps
    order_id    integer NOT NULL,
    customer_id integer NOT NULL REFERENCES customers (id),
    invoice_day date NOT NULL,                 -- the day of delivery
    net         numeric(12, 2) NOT NULL,
    vat         numeric(12, 2) NOT NULL,
    gross       numeric(12, 2) NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE orders (
    id           integer PRIMARY KEY,
    customer_id  integer NOT NULL REFERENCES customers (id),
    status       text NOT NULL,                -- open, delivered, cancelled
    delivered_at timestamptz,
    invoice_id   integer REFERENCES invoices (id)
);

CREATE TABLE order_lines (
    order_id   integer NOT NULL REFERENCES orders (id),
    position   integer NOT NULL,
    sku        text NOT NULL,
    quantity   integer NOT NULL,
    unit_price numeric(12, 2) NOT NULL,
    PRIMARY KEY (order_id, position)
);
