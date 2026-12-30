-- Every line of the export that belongs to the three days of this run, readable or not.
-- The procedure decided line by line, inside a loop. Here each of its decisions is a column.
with export as (
    select
        line_id,
        store,
        article,
        sold_on as sold_on_text,
        qty as qty_text,
        replace(gross, ',', '.') as gross_text,
        case when pg_input_is_valid(sold_on, 'date') then sold_on::date end as sold_on
    from {{ source('src', 'sales_lines') }}
),

checked as (
    select
        *,
        -- what the exception handler of the loop wrote into the rejects, in the order the loop met it
        case
            when sold_on is null then (pg_input_error_info(sold_on_text, 'date')).message
            when not pg_input_is_valid(gross_text, 'numeric(12,2)') then (pg_input_error_info(gross_text, 'numeric(12,2)')).message
            when not pg_input_is_valid(qty_text, 'integer') then (pg_input_error_info(qty_text, 'integer')).message
        end as reject_reason
    from export
    where sold_on is null or {{ in_window('sold_on') }}
),

readable as (
    select
        line_id, store, article, sold_on, reject_reason,
        case when reject_reason is null then qty_text::integer end as qty,
        case when reject_reason is null then gross_text::numeric(12,2) end as gross
    from checked
)

select
    l.line_id,
    l.sold_on,
    l.store,
    r.region,
    l.article,
    a.article is not null as article_known,
    -- IF NOT FOUND in the procedure
    coalesce(a.article_group, 'SONSTIGE') as article_group,
    l.qty,
    l.gross,
    coalesce(a.vat_rate, 19.0)::numeric(4,1) as vat_rate,
    l.reject_reason
from readable l
left join {{ source('src', 'articles') }} a on a.article = l.article
-- SELECT ... INTO took one row, whichever came first. This takes the one that was valid on the day of the sale.
left join lateral (
    select region
    from {{ source('src', 'store_region') }} r
    where r.store = l.store and r.valid_from <= l.sold_on
    order by r.valid_from desc
    limit 1
) r on true
