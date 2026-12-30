-- The nightly load, as it has run since the warehouse exists. One call, one transaction.
CREATE SCHEMA IF NOT EXISTS etl;

CREATE OR REPLACE PROCEDURE etl.load_sales(p_day date)
LANGUAGE plpgsql AS $$
DECLARE
    r         record;
    v_day     date;
    v_qty     integer;
    v_gross   numeric(12,2);
    v_region  text;
    v_group   text;
    v_rate    numeric(4,1);
    v_net     numeric(12,2);
BEGIN
    DELETE FROM dwh.rejects WHERE night = p_day;
    -- stores deliver late and correct what they have sent: the last three days are loaded again every night
    DELETE FROM dwh.fact_sales WHERE sold_on BETWEEN p_day - 2 AND p_day;

    FOR r IN SELECT * FROM src.sales_lines LOOP
        BEGIN
            v_day := r.sold_on::date;
            CONTINUE WHEN v_day < p_day - 2 OR v_day > p_day;
            v_gross := replace(r.gross, ',', '.')::numeric;
            v_qty := r.qty::integer;

            SELECT region INTO v_region FROM src.store_region WHERE store = r.store;

            SELECT article_group, vat_rate INTO v_group, v_rate FROM src.articles WHERE article = r.article;
            IF NOT FOUND THEN
                v_group := 'SONSTIGE';
                v_rate := 19.0;
            END IF;

            v_net := v_gross / (1 + v_rate / 100);

            INSERT INTO dwh.fact_sales (line_id, sold_on, store, region, article, article_group, qty, gross, vat_rate, net, vat)
            VALUES (r.line_id, v_day, r.store, v_region, r.article, v_group, v_qty, v_gross, v_rate, v_net, v_gross - v_net);
        EXCEPTION WHEN OTHERS THEN
            INSERT INTO dwh.rejects (night, line_id, reason) VALUES (p_day, r.line_id, SQLERRM);
        END;
    END LOOP;
END $$;

CREATE OR REPLACE PROCEDURE etl.build_daily(p_day date)
LANGUAGE plpgsql AS $$
BEGIN
    DELETE FROM dwh.agg_daily_revenue WHERE day BETWEEN p_day - 2 AND p_day;

    INSERT INTO dwh.agg_daily_revenue (day, region, lines, qty, gross, net)
    SELECT sold_on, region, count(*), sum(qty), sum(gross), sum(net)
    FROM dwh.fact_sales
    WHERE sold_on BETWEEN p_day - 2 AND p_day
    GROUP BY sold_on, region;
END $$;

CREATE OR REPLACE PROCEDURE etl.nightly(p_day date DEFAULT current_date - 1)
LANGUAGE plpgsql AS $$
BEGIN
    CALL etl.load_sales(p_day);
    CALL etl.build_daily(p_day);
END $$;
