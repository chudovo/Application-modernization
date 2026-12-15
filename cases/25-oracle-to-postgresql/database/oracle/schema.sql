-- The schema as it runs on Oracle. Statements are separated by a line with a single slash, as in SQL*Plus.

CREATE TABLE customers (
    id            NUMBER(10)    NOT NULL PRIMARY KEY,
    title         VARCHAR2(20),
    first_name    VARCHAR2(40)  NOT NULL,
    last_name     VARCHAR2(40)  NOT NULL,
    iban          VARCHAR2(34),
    credit_limit  NUMBER(12,2)  NOT NULL
)
/
CREATE TABLE products (
    id            NUMBER(10)    NOT NULL PRIMARY KEY,
    sku           VARCHAR2(20)  NOT NULL,
    variant       VARCHAR2(20),
    name          VARCHAR2(80)  NOT NULL,
    unit_price    NUMBER        NOT NULL,
    pack_size     NUMBER(5)     NOT NULL,
    released_on   DATE          NOT NULL,
    restock_on    DATE,
    CONSTRAINT products_sku_variant UNIQUE (sku, variant)
)
/
CREATE TABLE discount_codes (
    code          VARCHAR2(20)  NOT NULL PRIMARY KEY,
    percent       NUMBER(3)     NOT NULL
)
/
CREATE TABLE orders (
    id               NUMBER(10)   NOT NULL PRIMARY KEY,
    customer_id      NUMBER(10)   NOT NULL REFERENCES customers (id),
    placed_at        DATE         NOT NULL,
    shipped_at       DATE,
    note             VARCHAR2(200),
    discount_code    VARCHAR2(20),
    discount_percent NUMBER(3)
)
/
CREATE TABLE order_lines (
    order_id      NUMBER(10)    NOT NULL REFERENCES orders (id),
    line_no       NUMBER(3)     NOT NULL,
    product_id    NUMBER(10)    NOT NULL REFERENCES products (id),
    quantity      NUMBER(10)    NOT NULL,
    unit_price    NUMBER        NOT NULL,
    PRIMARY KEY (order_id, line_no)
)
/
CREATE TABLE audit_log (
    id            NUMBER(10)    NOT NULL PRIMARY KEY,
    at            DATE          NOT NULL,
    message       VARCHAR2(200) NOT NULL
)
/
CREATE SEQUENCE products_seq START WITH 6
/
CREATE SEQUENCE orders_seq START WITH 5
/
CREATE SEQUENCE audit_seq
/
CREATE PROCEDURE apply_discount (p_order IN NUMBER, p_code IN VARCHAR2) AS
    v_percent discount_codes.percent%TYPE;
BEGIN
    -- No row: SELECT INTO raises NO_DATA_FOUND (ORA-01403), and the caller reports an unknown code.
    SELECT percent INTO v_percent FROM discount_codes WHERE code = p_code;
    UPDATE orders SET discount_code = p_code, discount_percent = v_percent WHERE id = p_order;
END;
/
CREATE PROCEDURE log_refusal (p_message IN VARCHAR2) AS
    PRAGMA AUTONOMOUS_TRANSACTION;
BEGIN
    -- Runs in a transaction of its own: the entry stays when the caller rolls the order back.
    INSERT INTO audit_log (id, at, message) VALUES (audit_seq.NEXTVAL, SYSDATE, p_message);
    COMMIT;
END;
/
