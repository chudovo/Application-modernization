-- The bytes in the tables are already UTF-8; only the label on the columns is wrong.
-- Going through a binary type changes the label and leaves the bytes alone.
-- A plain "CONVERT TO CHARACTER SET utf8mb4" would do the opposite: keep the characters "Ã¼" and store them as four bytes.
-- Run with the application stopped: each statement rewrites its table.
ALTER TABLE customers
  MODIFY name VARBINARY(100) NOT NULL,
  MODIFY city VARBINARY(60) NOT NULL DEFAULT '',
  MODIFY email VARBINARY(100) NOT NULL;
ALTER TABLE customers
  MODIFY name VARCHAR(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
  MODIFY city VARCHAR(60) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT '',
  MODIFY email VARCHAR(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
  DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

ALTER TABLE products
  MODIFY sku VARBINARY(20) NOT NULL,
  MODIFY name VARBINARY(100) NOT NULL;
ALTER TABLE products
  MODIFY sku VARCHAR(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
  MODIFY name VARCHAR(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
  DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

ALTER TABLE users
  MODIFY login VARBINARY(30) NOT NULL;
ALTER TABLE users
  MODIFY login VARCHAR(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
  DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

ALTER TABLE orders DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;
ALTER TABLE order_lines DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;
