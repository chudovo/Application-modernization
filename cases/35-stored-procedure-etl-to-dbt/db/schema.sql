-- The warehouse as it stands on the server: created once, years ago, and filled every night since.
DROP SCHEMA IF EXISTS src, dwh, dwh_staging, reporting, etl CASCADE;

-- What the import of the till system leaves behind every night: text columns, as they were in the file.
-- The export holds the lines of the last three days. Older days exist only in the warehouse.
CREATE SCHEMA src;
CREATE TABLE src.sales_lines (
    line_id  text,
    sold_on  text,
    store    text,
    article  text,
    qty      text,
    gross    text
);
CREATE TABLE src.articles (
    article        text PRIMARY KEY,
    article_group  text NOT NULL,
    vat_rate       numeric(4,1) NOT NULL
);
CREATE TABLE src.store_region (
    store       text NOT NULL,
    region      text NOT NULL,
    valid_from  date NOT NULL
);

CREATE SCHEMA dwh;
CREATE TABLE dwh.fact_sales (
    line_id        text PRIMARY KEY,
    sold_on        date NOT NULL,
    store          text NOT NULL,
    region         text,
    article        text NOT NULL,
    article_group  text NOT NULL,
    qty            integer NOT NULL,
    gross          numeric(12,2) NOT NULL,
    vat_rate       numeric(4,1) NOT NULL,
    net            numeric(12,2) NOT NULL,
    vat            numeric(12,2) NOT NULL
);
CREATE INDEX fact_sales_sold_on ON dwh.fact_sales (sold_on);

CREATE TABLE dwh.agg_daily_revenue (
    day     date NOT NULL,
    region  text NOT NULL,
    lines   integer NOT NULL,
    qty     integer NOT NULL,
    gross   numeric(14,2) NOT NULL,
    net     numeric(14,2) NOT NULL,
    PRIMARY KEY (day, region)
);

CREATE TABLE dwh.rejects (
    night    date NOT NULL,
    line_id  text,
    reason   text NOT NULL
);

-- Controlling reads the daily revenue, and nothing else.
GRANT USAGE ON SCHEMA dwh TO reporting;
GRANT SELECT ON dwh.agg_daily_revenue TO reporting;

-- A view somebody made by hand for the monthly report of controlling. It is in no repository.
CREATE SCHEMA reporting;
CREATE VIEW reporting.month_revenue AS
    SELECT date_trunc('month', day)::date AS month, region, sum(lines) AS lines, sum(gross) AS gross, sum(net) AS net
    FROM dwh.agg_daily_revenue
    GROUP BY 1, 2;
GRANT USAGE ON SCHEMA reporting TO reporting;
GRANT SELECT ON reporting.month_revenue TO reporting;
