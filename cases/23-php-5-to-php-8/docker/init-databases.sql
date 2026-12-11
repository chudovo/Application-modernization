-- One server, one database per version under test.
CREATE DATABASE shop_before;
CREATE DATABASE shop_unchanged;
CREATE DATABASE shop_first_port;
CREATE DATABASE shop_after_step1;
CREATE DATABASE shop_after;
CREATE USER 'shop'@'%' IDENTIFIED BY 'shop';
GRANT SELECT, INSERT, UPDATE, DELETE ON `shop\_%`.* TO 'shop'@'%';
