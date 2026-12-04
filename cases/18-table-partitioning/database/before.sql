-- The table before the change: one heap table that has been growing for years.

CREATE SEQUENCE event_ids;

CREATE TABLE events (
    id           bigint      NOT NULL DEFAULT nextval('event_ids') PRIMARY KEY,
    event_key    uuid        NOT NULL UNIQUE,   -- chosen by the sender; a retry carries the same key
    occurred_at  timestamptz NOT NULL,
    account_id   integer     NOT NULL,
    kind         text        NOT NULL,
    amount_cents bigint      NOT NULL,
    payload      jsonb       NOT NULL DEFAULT '{}'
);
CREATE INDEX ix_events_occurred_at ON events (occurred_at);
CREATE INDEX ix_events_account ON events (account_id, occurred_at);

CREATE TABLE event_notes (
    id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    event_id bigint NOT NULL CONSTRAINT fk_event_notes_event REFERENCES events (id) ON DELETE CASCADE,
    note     text   NOT NULL
);
CREATE INDEX ix_event_notes_event ON event_notes (event_id);
