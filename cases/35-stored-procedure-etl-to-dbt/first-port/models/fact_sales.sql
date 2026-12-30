-- etl.load_sales as a model: the cursor became a select, the two lookups became joins,
-- and new days are appended the way the dbt documentation shows it.
{{ config(materialized='incremental') }}

with lines as (
    select
        s.line_id,
        s.sold_on::date as sold_on,
        s.store,
        r.region,
        s.article,
        a.article_group,
        s.qty::integer as qty,
        replace(s.gross, ',', '.')::numeric as gross,
        a.vat_rate
    from {{ source('src', 'sales_lines') }} s
    join {{ source('src', 'store_region') }} r on r.store = s.store
    join {{ source('src', 'articles') }} a on a.article = s.article
)

select
    line_id, sold_on, store, region, article, article_group, qty, gross, vat_rate,
    gross / (1 + vat_rate / 100) as net,
    gross - gross / (1 + vat_rate / 100) as vat
from lines
{% if is_incremental() %}
where sold_on > (select max(sold_on) from {{ this }})
{% endif %}
