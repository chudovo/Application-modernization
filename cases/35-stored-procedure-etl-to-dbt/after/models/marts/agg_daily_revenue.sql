{{ config(
    pre_hook="delete from {{ this }} where {{ in_window('day') }}",
    grants={'select': ['reporting']}
) }}

select
    sold_on as day,
    region,
    count(*)::integer as lines,
    sum(qty)::integer as qty,
    sum(gross)::numeric(14,2) as gross,
    sum(net)::numeric(14,2) as net
from {{ ref('fact_sales') }}
where {{ in_window('sold_on') }}
group by sold_on, region
