-- Step 1, expand. Nothing changes for the running release.
-- event_refs holds what has to be unique across all partitions: the id and the sender's key. It is not partitioned.

CREATE TABLE event_refs (
    id          bigint      PRIMARY KEY,
    event_key   uuid        NOT NULL UNIQUE,
    occurred_at timestamptz NOT NULL            -- tells a lookup by id which partition to open
);
CREATE INDEX ix_event_refs_occurred_at ON event_refs (occurred_at);

-- The old release knows nothing about event_refs, so a trigger keeps it up to date for that release.
CREATE FUNCTION events_keep_ref() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    holder bigint;
BEGIN
    IF TG_OP = 'INSERT' THEN
        -- A retry of an event that is already stored: leave it to the statement's own ON CONFLICT.
        IF EXISTS (SELECT 1 FROM events WHERE event_key = NEW.event_key) THEN
            RETURN NEW;
        END IF;
        -- Waits here if a new release is storing the same key right now.
        INSERT INTO event_refs (id, event_key, occurred_at) VALUES (NEW.id, NEW.event_key, NEW.occurred_at)
        ON CONFLICT DO NOTHING;
        IF NOT FOUND THEN
            SELECT id INTO holder FROM event_refs WHERE event_key = NEW.event_key;
            IF holder IS NOT NULL AND holder <> NEW.id THEN
                RETURN NULL;   -- the other release stored it first: skip the row, as ON CONFLICT DO NOTHING would
            END IF;
        END IF;
        RETURN NEW;
    ELSIF TG_OP = 'UPDATE' THEN
        UPDATE event_refs SET occurred_at = NEW.occurred_at WHERE id = NEW.id AND occurred_at <> NEW.occurred_at;
        RETURN NEW;
    ELSE
        DELETE FROM event_refs WHERE id = OLD.id;
        RETURN OLD;
    END IF;
END $$;

CREATE TRIGGER events_ref_insert BEFORE INSERT ON events FOR EACH ROW EXECUTE FUNCTION events_keep_ref();
CREATE TRIGGER events_ref_update AFTER UPDATE OF occurred_at ON events FOR EACH ROW EXECUTE FUNCTION events_keep_ref();
CREATE TRIGGER events_ref_delete AFTER DELETE ON events FOR EACH ROW EXECUTE FUNCTION events_keep_ref();

-- Next: backfill event_refs in batches (Migration.cs), then step 2.
