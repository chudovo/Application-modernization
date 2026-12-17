-- Steps 3 and 5 of the wiki page. The PostgreSQL image runs the files in
-- /docker-entrypoint-initdb.d when it starts.
CREATE ROLE shop_app LOGIN PASSWORD 'APP_PASSWORD';
CREATE ROLE shop_report LOGIN PASSWORD 'REPORT_PASSWORD';
CREATE DATABASE shop OWNER shop_app;
\connect shop
GRANT ALL ON ALL TABLES IN SCHEMA public TO shop_report;
