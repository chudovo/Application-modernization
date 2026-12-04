-- Step 4, swap. One short transaction; the migrator runs it with a lock timeout and retries.

LOCK TABLE events IN ACCESS EXCLUSIVE MODE;

DROP TRIGGER events_mirror ON events;
DROP TRIGGER events_ref_insert ON events;
DROP TRIGGER events_ref_update ON events;
DROP TRIGGER events_ref_delete ON events;

ALTER TABLE events RENAME TO events_old;
ALTER TABLE events_new RENAME TO events;
