-- A few rows as the old application left them. Account 1 is used by the behaviour checks.
INSERT INTO events (event_key, occurred_at, account_id, kind, amount_cents) VALUES
    ('00000000-0000-0000-0000-000000000001', '2025-03-14 09:15:00+00', 1, 'payment',  1999),
    ('00000000-0000-0000-0000-000000000002', '2025-03-31 23:59:59+00', 1, 'payment',   500),
    ('00000000-0000-0000-0000-000000000003', '2025-04-01 00:00:00+00', 1, 'refund',   -500),
    ('00000000-0000-0000-0000-000000000004', '2025-11-20 12:00:00+00', 1, 'payment', 12000),
    ('00000000-0000-0000-0000-000000000005', '2026-06-02 08:30:00+00', 2, 'payment',   750),
    ('00000000-0000-0000-0000-000000000006', '2026-11-30 17:45:00+00', 1, 'payment',  4200);

INSERT INTO event_notes (event_id, note)
SELECT id, 'checked by support' FROM events WHERE event_key = '00000000-0000-0000-0000-000000000003';
