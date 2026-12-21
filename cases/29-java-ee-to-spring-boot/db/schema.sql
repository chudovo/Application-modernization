-- The existing database of the seminar desk, as the Java EE application left it.
-- Every run of run.sh drops and restores it.
DROP TABLE IF EXISTS booking, course, cost_center, counter;

CREATE TABLE course (
    code        varchar(20)   PRIMARY KEY,
    title       varchar(120)  NOT NULL,
    capacity    integer       NOT NULL,
    seats_taken integer       NOT NULL,
    price       numeric(10,2) NOT NULL,
    cancelled   boolean       NOT NULL DEFAULT false
);

CREATE TABLE cost_center (
    code   varchar(10)   PRIMARY KEY,
    budget numeric(10,2) NOT NULL,
    spent  numeric(10,2) NOT NULL
);

-- No unique constraint on number: the application has handed out numbers one at a time since 2014.
CREATE TABLE booking (
    id           bigserial     PRIMARY KEY,
    number       varchar(20)   NOT NULL,
    course_code  varchar(20)   NOT NULL REFERENCES course (code),
    participant  varchar(120)  NOT NULL,
    email        varchar(120)  NOT NULL,
    cost_center  varchar(10)   NOT NULL REFERENCES cost_center (code),
    status       varchar(12)   NOT NULL,
    note         varchar(500),
    invoice_no   varchar(20),
    booked_at    timestamp     NOT NULL,
    cancelled_at timestamp,
    hold_until   timestamp
);

CREATE TABLE counter (
    name    varchar(20) PRIMARY KEY,
    last_no integer     NOT NULL
);

INSERT INTO course (code, title, capacity, seats_taken, price) VALUES
    ('JAVA-101', 'Java for maintainers',          12,  2, 480.00),
    ('PM-110',   'Project management basics',     15,  0, 320.00),
    ('SQL-200',  'SQL tuning',                     2,  2, 390.00),
    ('ARCH-300', 'Architecture of large systems', 200, 0, 100.00),
    ('SEC-150',  'Secure coding',                 10,  1, 250.00);

INSERT INTO cost_center (code, budget, spent) VALUES
    ('CC-100', 500000.00, 1990.00),
    ('CC-200',    500.00,  450.00);

INSERT INTO booking (number, course_code, participant, email, cost_center, status, note, invoice_no, booked_at, cancelled_at) VALUES
    ('B-00038', 'SEC-150',  'Jonas Weber',   'jonas.weber@example.com',   'CC-100', 'CONFIRMED', NULL,         NULL,          '2026-03-02 09:12:44', NULL),
    ('B-00039', 'SQL-200',  'Maria Schulz',  'maria.schulz@example.com',  'CC-100', 'CONFIRMED', NULL,         NULL,          '2026-03-04 14:01:09', NULL),
    ('B-00040', 'SQL-200',  'Tim Becker',    'tim.becker@example.com',    'CC-100', 'CONFIRMED', NULL,         NULL,          '2026-03-04 14:03:51', NULL),
    ('B-00041', 'JAVA-101', 'Anna Lehmann',  'anna.lehmann@example.com',  'CC-100', 'CONFIRMED', 'vegetarian', 'R-2026-0412', '2026-03-05 10:30:00', NULL),
    ('B-00042', 'JAVA-101', 'Peter Krause',  'peter.krause@example.com',  'CC-100', 'CANCELLED', NULL,         NULL,          '2026-07-14 08:45:10', '2026-07-20 16:20:05'),
    ('B-00043', 'JAVA-101', 'Lena Hoffmann', 'lena.hoffmann@example.com', 'CC-100', 'CONFIRMED', NULL,         NULL,          '2026-07-15 11:05:30', NULL);

INSERT INTO counter (name, last_no) VALUES ('booking', 43);
