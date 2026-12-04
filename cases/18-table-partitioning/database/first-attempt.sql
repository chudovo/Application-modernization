-- The first attempt: the table from before.sql, declared as partitioned, with the changes PostgreSQL insists on.

CREATE SEQUENCE event_ids;

CREATE TABLE events (
    id           bigint      NOT NULL DEFAULT nextval('event_ids'),
    event_key    uuid        NOT NULL,
    occurred_at  timestamptz NOT NULL,
    account_id   integer     NOT NULL,
    kind         text        NOT NULL,
    amount_cents bigint      NOT NULL,
    payload      jsonb       NOT NULL DEFAULT '{}',
    -- PRIMARY KEY (id) and UNIQUE (event_key) are refused: "unique constraint on partitioned table must include
    -- all partitioning columns". Adding the column makes the error go away.
    PRIMARY KEY (id, occurred_at),
    UNIQUE (event_key, occurred_at)
) PARTITION BY RANGE (occurred_at);
CREATE INDEX ix_events_account ON events (account_id, occurred_at);

CREATE TABLE event_notes (
    id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- REFERENCES events (id) is refused: "there is no unique constraint matching given keys for referenced table".
    event_id bigint NOT NULL,
    note     text   NOT NULL
);
CREATE INDEX ix_event_notes_event ON event_notes (event_id);

-- One partition per month, from the oldest data to the month after the current one (tests run as of December 2026).
DO $$
DECLARE
    month date := DATE '2025-01-01';
BEGIN
    WHILE month <= DATE '2027-01-01' LOOP
        EXECUTE format('CREATE TABLE events_%s PARTITION OF events FOR VALUES FROM (%L) TO (%L)',
                       to_char(month, 'YYYY_MM'), month::text || ' 00:00:00+00', (month + interval '1 month')::date::text || ' 00:00:00+00');
        month := month + interval '1 month';
    END LOOP;
END $$;
