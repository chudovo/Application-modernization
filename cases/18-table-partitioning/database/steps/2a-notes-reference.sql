-- Step 2, after event_refs is complete: notes point at event_refs, because a partitioned table cannot be the target
-- of a foreign key on id alone. NOT VALID first, so no table is scanned while the strongest lock is held.
--
-- Three files, three transactions. As one transaction this step locked event_refs first and events last, while
-- every insert of the application locks events first and event_refs (through the trigger) second. Under load the
-- two waited for each other until the lock timeout, on each of 50 attempts.

ALTER TABLE event_notes
    ADD CONSTRAINT fk_event_notes_ref FOREIGN KEY (event_id) REFERENCES event_refs (id) ON DELETE CASCADE NOT VALID;
