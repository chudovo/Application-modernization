-- The database as it has been since 2009. The server default was latin1 when the tables were created,
-- and nobody chose it. The application sends UTF-8 bytes over a latin1 connection, so every umlaut is
-- stored as two latin1 characters ("MÃ¼ller"). The old application reads it back the same way and never notices.
CREATE TABLE users (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  login VARCHAR(30) NOT NULL UNIQUE,
  password CHAR(32) NOT NULL                      -- md5()
) ENGINE=InnoDB DEFAULT CHARSET=latin1;

CREATE TABLE customers (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  name VARCHAR(100) NOT NULL,
  city VARCHAR(60) NOT NULL DEFAULT '',
  email VARCHAR(100) NOT NULL,
  UNIQUE KEY uq_customers_email (email)
) ENGINE=InnoDB DEFAULT CHARSET=latin1;

CREATE TABLE products (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  sku VARCHAR(20) NOT NULL UNIQUE,
  name VARCHAR(100) NOT NULL,
  price DECIMAL(10,2) NOT NULL,
  vat_percent INT NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=latin1;

CREATE TABLE orders (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  customer_id INT NOT NULL,
  created DATETIME NOT NULL,
  discount_percent INT NOT NULL DEFAULT 0,
  net DECIMAL(10,2) NOT NULL,
  vat DECIMAL(10,2) NOT NULL,
  shipping DECIMAL(10,2) NOT NULL,
  total DECIMAL(10,2) NOT NULL,
  KEY ix_orders_created (created)
) ENGINE=InnoDB DEFAULT CHARSET=latin1;

CREATE TABLE order_lines (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  order_id INT NOT NULL,
  product_id INT NOT NULL,
  qty INT NOT NULL,
  price DECIMAL(10,2) NOT NULL,
  KEY ix_order_lines_order (order_id)
) ENGINE=InnoDB DEFAULT CHARSET=latin1;
