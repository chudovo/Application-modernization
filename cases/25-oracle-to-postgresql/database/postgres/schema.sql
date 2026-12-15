-- The schema after the checks. Every line that differs from the first translation says what Oracle did.

CREATE TABLE customers (
    id            integer       NOT NULL PRIMARY KEY,
    -- Oracle stores '' as NULL. The application sends NULL now, and the checks keep any other writer to the same rule.
    title         varchar(20)   CHECK (title <> ''),
    first_name    varchar(40)   NOT NULL CHECK (first_name <> ''),
    last_name     varchar(40)   NOT NULL CHECK (last_name <> ''),
    iban          varchar(34)   CHECK (iban <> ''),
    credit_limit  numeric(12,2) NOT NULL
);
CREATE TABLE products (
    id            integer       NOT NULL PRIMARY KEY,
    sku           varchar(20)   NOT NULL CHECK (sku <> ''),
    variant       varchar(20)   CHECK (variant <> ''),
    name          varchar(80)   NOT NULL CHECK (name <> ''),
    -- A NUMBER without precision is an exact decimal. numeric is too; double precision is not.
    unit_price    numeric       NOT NULL,
    pack_size     integer       NOT NULL,
    -- An Oracle DATE carries hours, minutes and seconds.
    released_on   timestamp(0)  NOT NULL,
    restock_on    timestamp(0),
    -- Oracle treats two rows with the same SKU and no variant as duplicates. PostgreSQL does only when told to.
    CONSTRAINT products_sku_variant UNIQUE NULLS NOT DISTINCT (sku, variant)
);
CREATE TABLE discount_codes (
    code          varchar(20)   NOT NULL PRIMARY KEY,
    percent       integer       NOT NULL
);
CREATE TABLE orders (
    id               integer      NOT NULL PRIMARY KEY,
    customer_id      integer      NOT NULL REFERENCES customers (id),
    placed_at        timestamp(0) NOT NULL,
    shipped_at       timestamp(0),
    note             varchar(200) CHECK (note <> ''),
    discount_code    varchar(20)  CHECK (discount_code <> ''),
    discount_percent integer
);
CREATE TABLE order_lines (
    order_id      integer       NOT NULL REFERENCES orders (id),
    line_no       integer       NOT NULL,
    product_id    integer       NOT NULL REFERENCES products (id),
    quantity      integer       NOT NULL,
    unit_price    numeric       NOT NULL,
    PRIMARY KEY (order_id, line_no)
);
CREATE TABLE audit_log (
    id            integer       NOT NULL PRIMARY KEY,
    at            timestamp(0)  NOT NULL,
    message       varchar(200)  NOT NULL CHECK (message <> '')
);
CREATE SEQUENCE products_seq START WITH 6;
CREATE SEQUENCE orders_seq START WITH 5;
CREATE SEQUENCE audit_seq;

-- Oracle's ADD_MONTHS: the last day of a month stays the last day of a month (28 February + 1 = 31 March).
-- "+ interval '1 month'" keeps the day number instead (28 March).
CREATE FUNCTION add_months (d timestamp, months integer) RETURNS timestamp LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE
        WHEN d::date = (date_trunc('month', d) + interval '1 month - 1 day')::date
        THEN date_trunc('month', d + make_interval(months => months)) + interval '1 month - 1 day' + (d - date_trunc('day', d))
        ELSE d + make_interval(months => months)
    END
$$;

CREATE PROCEDURE apply_discount (p_order integer, p_code varchar) LANGUAGE plpgsql AS $$
DECLARE
    v_percent discount_codes.percent%TYPE;
BEGIN
    -- Without STRICT, a SELECT INTO that finds no row sets the variable to NULL and carries on.
    -- With it, PL/pgSQL raises no_data_found (P0002), as PL/SQL always did.
    SELECT percent INTO STRICT v_percent FROM discount_codes WHERE code = p_code;
    UPDATE orders SET discount_code = p_code, discount_percent = v_percent WHERE id = p_order;
END;
$$;

-- log_refusal is gone. PostgreSQL has no autonomous transactions: the application writes the audit entry over a
-- connection of its own (PostgresStore.LogRefusalAsync), so that it survives the rollback of the order.
