-- Step 5, contract. Until here the swap can be undone by renaming back and replaying what changed since.

DROP TABLE events_old;
DROP FUNCTION events_mirror();
DROP FUNCTION events_keep_ref();
