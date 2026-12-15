-- The first translation of the Oracle schema: type for type, statement for statement.
-- NUMBER(p) -> integer, NUMBER(p,s) -> numeric(p,s), NUMBER -> double precision, VARCHAR2 -> varchar, DATE -> date.
-- Every statement here is valid PostgreSQL. What it changes is listed in the README.

CREATE TABLE customers (
    id            integer       NOT NULL PRIMARY KEY,
    title         varchar(20),
    first_name    varchar(40)   NOT NULL,
    last_name     varchar(40)   NOT NULL,
    iban          varchar(34),
    credit_limit  numeric(12,2) NOT NULL
);
CREATE TABLE products (
    id            integer       NOT NULL PRIMARY KEY,
    sku           varchar(20)   NOT NULL,
    variant       varchar(20),
    name          varchar(80)   NOT NULL,
    unit_price    double precision NOT NULL,
    pack_size     integer       NOT NULL,
    released_on   date          NOT NULL,
    restock_on    date,
    CONSTRAINT products_sku_variant UNIQUE (sku, variant)
);
CREATE TABLE discount_codes (
    code          varchar(20)   NOT NULL PRIMARY KEY,
    percent       integer       NOT NULL
);
CREATE TABLE orders (
    id               integer      NOT NULL PRIMARY KEY,
    customer_id      integer      NOT NULL REFERENCES customers (id),
    placed_at        date         NOT NULL,
    shipped_at       date,
    note             varchar(200),
    discount_code    varchar(20),
    discount_percent integer
);
CREATE TABLE order_lines (
    order_id      integer       NOT NULL REFERENCES orders (id),
    line_no       integer       NOT NULL,
    product_id    integer       NOT NULL REFERENCES products (id),
    quantity      integer       NOT NULL,
    unit_price    double precision NOT NULL,
    PRIMARY KEY (order_id, line_no)
);
CREATE TABLE audit_log (
    id            integer       NOT NULL PRIMARY KEY,
    at            date          NOT NULL,
    message       varchar(200)  NOT NULL
);
CREATE SEQUENCE products_seq START WITH 6;
CREATE SEQUENCE orders_seq START WITH 5;
CREATE SEQUENCE audit_seq;

CREATE PROCEDURE apply_discount (p_order integer, p_code varchar) LANGUAGE plpgsql AS $$
DECLARE
    v_percent discount_codes.percent%TYPE;
BEGIN
    SELECT percent INTO v_percent FROM discount_codes WHERE code = p_code;
    UPDATE orders SET discount_code = p_code, discount_percent = v_percent WHERE id = p_order;
END;
$$;

CREATE PROCEDURE log_refusal (p_message varchar) LANGUAGE plpgsql AS $$
BEGIN
    -- PRAGMA AUTONOMOUS_TRANSACTION has no counterpart and was dropped. So was the COMMIT:
    -- PostgreSQL refuses it in a procedure that is called inside the caller's transaction.
    INSERT INTO audit_log (id, at, message) VALUES (nextval('audit_seq'), LOCALTIMESTAMP, p_message);
END;
$$;
