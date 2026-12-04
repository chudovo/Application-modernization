-- Step 3, build. The partitioned table is created next to the old one. Run after the new release is the only one
-- deployed. Rows outside the monthly partitions land in the default partition.

CREATE TABLE events_new (
    id           bigint      NOT NULL DEFAULT nextval('event_ids'),
    event_key    uuid        NOT NULL,
    occurred_at  timestamptz NOT NULL,
    account_id   integer     NOT NULL,
    kind         text        NOT NULL,
    amount_cents bigint      NOT NULL,
    payload      jsonb       NOT NULL DEFAULT '{}',
    PRIMARY KEY (id, occurred_at)
) PARTITION BY RANGE (occurred_at);
CREATE INDEX ix_events_part_account ON events_new (account_id, occurred_at);

CREATE TABLE events_default PARTITION OF events_new DEFAULT;

-- Next: add the monthly partitions (Partitions.EnsureMonthsAsync), then step 3b. In this order the mirror never
-- writes a row into the default partition that belongs to a month about to get its own partition.
