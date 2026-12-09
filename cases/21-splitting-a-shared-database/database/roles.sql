-- A login per service. Roles belong to the server, not to a database, so this script can be run again.
-- The password is for local servers and CI only.
DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'customers_svc') THEN CREATE ROLE customers_svc LOGIN PASSWORD 'local_dev_only'; END IF;
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'orders_svc') THEN CREATE ROLE orders_svc LOGIN PASSWORD 'local_dev_only'; END IF;
END $$;
