-- One database role per module, and one login for the application.
-- Roles belong to the server, not to a database, so this script can run more than once.
-- The password is for a throwaway local server. A real deployment takes it from its secret store.
DO $$
DECLARE module text;
BEGIN
    FOREACH module IN ARRAY ARRAY['catalog_module', 'orders_module', 'billing_module'] LOOP
        IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = module) THEN
            EXECUTE format('CREATE ROLE %I LOGIN PASSWORD %L', module, 'local_dev_only');
        END IF;
    END LOOP;

    -- The application logs in as shop_app. On its own this role may do nothing: it does not inherit the rights
    -- of the module roles, it can only switch to one of them (SET LOCAL ROLE) for the statements of that module.
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'shop_app') THEN
        CREATE ROLE shop_app LOGIN PASSWORD 'local_dev_only' NOINHERIT;
        GRANT catalog_module, orders_module, billing_module TO shop_app WITH INHERIT FALSE, SET TRUE;
    END IF;
END $$;
