-- The claims of the expense desk as the old application left them: six claims of two employees.
CREATE TABLE claim (
  id            INT AUTO_INCREMENT PRIMARY KEY,
  number        VARCHAR(10),
  owner         VARCHAR(40)    NOT NULL,
  purpose       VARCHAR(200)   NOT NULL,
  cost_centre   VARCHAR(4)     NOT NULL,
  project       VARCHAR(10),
  trip_date     DATE           NOT NULL,
  overnight     BOOLEAN        NOT NULL,
  amount        DECIMAL(10, 2) NOT NULL,
  km            INT            NOT NULL,
  total         DECIMAL(10, 2) NOT NULL,
  status        VARCHAR(10)    NOT NULL,
  approved_by   VARCHAR(40),
  receipt_name  VARCHAR(200),
  receipt_type  VARCHAR(100),
  receipt       BLOB
);

INSERT INTO claim (number, owner, purpose, cost_centre, project, trip_date, overnight, amount, km, total, status, approved_by) VALUES
  ('RK-0001', 'anna',  'Kundentermin Hamburg',          '4100', 'P-2301', DATE '2026-09-14', TRUE,  189.00, 0,   189.00,  'genehmigt', 'carla'),
  ('RK-0002', 'bernd', 'Messe Hannover, Standdienst',   '4200', NULL,     DATE '2026-09-22', TRUE,  412.80, 310, 505.80,  'genehmigt', 'carla'),
  ('RK-0003', 'anna',  'Schulung Brandschutz, Kassel',  '4100', NULL,     DATE '2026-10-06', FALSE, 0.00,   148, 44.40,   'offen',     NULL),
  ('RK-0004', 'bernd', 'Lieferantenaudit Zwickau',      '4200', 'P-2417', DATE '2026-10-19', FALSE, 36.50,  264, 115.70,  'offen',     NULL),
  ('RK-0005', 'anna',  'Abnahme Anlage Köln',           '4100', 'P-2301', DATE '2026-11-03', TRUE,  1234.50, 0,  1234.50, 'offen',     NULL),
  ('RK-0006', 'bernd', 'Kundentermin München',          '4200', NULL,     DATE '2026-11-17', TRUE,  298.40, 0,   298.40,  'offen',     NULL);
