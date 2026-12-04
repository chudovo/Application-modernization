-- Reads every note, under a lock that lets the application read and write.
ALTER TABLE event_notes VALIDATE CONSTRAINT fk_event_notes_ref;
