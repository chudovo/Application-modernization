-- The catalog module: products, prices and stock. Nothing here points at another schema.
CREATE SCHEMA catalog;

CREATE TABLE catalog.products (
    sku   text PRIMARY KEY,
    name  text NOT NULL,
    price numeric(12,2) NOT NULL,
    stock integer NOT NULL CHECK (stock >= 0)
);

GRANT USAGE ON SCHEMA catalog TO catalog_module;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA catalog TO catalog_module;

INSERT INTO catalog.products VALUES ('CHAIR', 'Office chair', 49.90, 10), ('DESK', 'Standing desk', 199.00, 2), ('LAMP', 'Desk lamp', 15.50, 100);
