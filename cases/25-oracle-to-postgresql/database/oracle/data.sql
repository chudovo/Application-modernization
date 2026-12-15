INSERT INTO customers VALUES (1, NULL,  'Anna', 'Berg',      'DE89370400440532013000', 1000.00)
/
INSERT INTO customers VALUES (2, 'Dr.', 'Jan',  'de Vries',  'NL91ABNA0417164300',      500.00)
/
INSERT INTO customers VALUES (3, NULL,  'Zoe',  'Zimmer',    NULL,                      300.00)
/
INSERT INTO customers VALUES (4, NULL,  'Ömer', 'Österle',   'AT611904300234573201',   2000.00)
/
INSERT INTO customers VALUES (5, NULL,  'Karl', 'von Stein', 'DE02120300000000202051',  800.00)
/
INSERT INTO products VALUES (1, 'BOLT-M8',   NULL, 'Hex bolt M8',            0.35, 50, DATE '2026-01-05', DATE '2027-03-01')
/
INSERT INTO products VALUES (2, 'BOLT-M8',   'A2', 'Hex bolt M8, stainless', 0.70, 50, DATE '2026-01-05', DATE '2027-03-08')
/
INSERT INTO products VALUES (3, 'ANCHOR-10', NULL, 'Wall anchor 10 mm',      1.10,  2, DATE '2026-03-02', DATE '2027-03-01')
/
INSERT INTO products VALUES (4, 'DRILL-18V', NULL, 'Cordless drill 18 V',   33.10,  1, DATE '2027-01-15', NULL)
/
INSERT INTO products VALUES (5, 'CASE-L',    NULL, 'Tool case, large',      19.99,  1, DATE '2026-06-01', DATE '2027-04-12')
/
INSERT INTO discount_codes VALUES ('SPRING10', 10)
/
INSERT INTO orders VALUES (1, 1, TO_DATE('2027-01-11 09:15:00', 'YYYY-MM-DD HH24:MI:SS'), TO_DATE('2027-01-12 14:00:00', 'YYYY-MM-DD HH24:MI:SS'), 'Leave at gate 2', NULL, NULL)
/
INSERT INTO orders VALUES (2, 2, TO_DATE('2027-02-28 16:40:00', 'YYYY-MM-DD HH24:MI:SS'), NULL, NULL, NULL, NULL)
/
INSERT INTO orders VALUES (3, 4, TO_DATE('2027-02-27 08:05:00', 'YYYY-MM-DD HH24:MI:SS'), NULL, NULL, NULL, NULL)
/
INSERT INTO orders VALUES (4, 5, TO_DATE('2027-03-02 11:00:00', 'YYYY-MM-DD HH24:MI:SS'), NULL, 'Call before delivery', NULL, NULL)
/
INSERT INTO order_lines VALUES (1, 1, 5,   2, 19.99)
/
INSERT INTO order_lines VALUES (1, 2, 3,   7,  1.10)
/
INSERT INTO order_lines VALUES (2, 1, 4,   3, 33.10)
/
INSERT INTO order_lines VALUES (2, 2, 1, 120,  0.35)
/
INSERT INTO order_lines VALUES (3, 1, 5,  10, 19.99)
/
INSERT INTO order_lines VALUES (4, 1, 2, 100,  0.70)
/
