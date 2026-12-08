-- Run once before the first run of the new job. Safe to run again.

-- One invoice per order, as a rule of the database. Until now the rule was that Task Scheduler never starts
-- a second copy of the job. If this statement fails, the table already holds an order that was billed twice.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'invoices_one_per_order') THEN
        ALTER TABLE invoices ADD CONSTRAINT invoices_one_per_order UNIQUE (order_id);
    END IF;
END $$;

-- The days that are billed. Replaces C:\Billing\state\last-run.txt.
CREATE TABLE IF NOT EXISTS billing_runs (
    day         date PRIMARY KEY,
    invoices    integer NOT NULL,
    finished_at timestamptz NOT NULL DEFAULT now()
);

-- At cutover, carry the last day over from the file, or the first night of the new job bills only yesterday:
--   INSERT INTO billing_runs (day, invoices) VALUES ('<the date in last-run.txt>', 0) ON CONFLICT DO NOTHING;
