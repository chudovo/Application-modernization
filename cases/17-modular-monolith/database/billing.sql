-- The billing module: customers with their credit limits, and invoices.
CREATE SCHEMA billing;

CREATE TABLE billing.customers (
    id           text PRIMARY KEY,
    name         text NOT NULL,
    credit_limit numeric(12,2) NOT NULL
);

CREATE SEQUENCE billing.invoice_numbers;

CREATE TABLE billing.invoices (
    number      text PRIMARY KEY,
    order_id    bigint NOT NULL UNIQUE,
    customer_id text NOT NULL REFERENCES billing.customers,
    amount      numeric(12,2) NOT NULL,
    status      text NOT NULL
);

GRANT USAGE ON SCHEMA billing TO billing_module;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA billing TO billing_module;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA billing TO billing_module;

INSERT INTO billing.customers VALUES ('C-1', 'Nordwind GmbH', 5000.00), ('C-2', 'Kleinbetrieb e.K.', 100.00);
