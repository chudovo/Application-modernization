-- The tables as they have been for years. sales has no key: the load only ever appended.
CREATE TABLE sales (
    day          TEXT NOT NULL,
    store        TEXT NOT NULL,
    receipt      TEXT NOT NULL,
    time         TEXT NOT NULL,
    amount_cents INTEGER NOT NULL
);
CREATE TABLE daily (
    day           TEXT NOT NULL,
    store         TEXT NOT NULL,
    receipts      INTEGER NOT NULL,
    revenue_cents INTEGER NOT NULL,
    PRIMARY KEY (day, store)
);
