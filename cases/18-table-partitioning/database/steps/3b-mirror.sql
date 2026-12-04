-- Step 3b, mirror. From here on the partitioned table follows the old one.

-- Every change to the old table is repeated in the new one, in the same transaction.
CREATE FUNCTION events_mirror() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        DELETE FROM events_new WHERE id = OLD.id AND occurred_at = OLD.occurred_at;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        INSERT INTO events_new VALUES (NEW.*) ON CONFLICT (id, occurred_at) DO NOTHING;
    END IF;
    RETURN NULL;
END $$;

CREATE TRIGGER events_mirror AFTER INSERT OR UPDATE OR DELETE ON events FOR EACH ROW EXECUTE FUNCTION events_mirror();

-- Next: copy the existing rows in batches and compare the two tables (Migration.cs), then step 4.
