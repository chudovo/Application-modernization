-- etl.build_daily as a model.
{{ config(materialized='table') }}

select
    sold_on as day,
    region,
    count(*)::integer as lines,
    sum(qty)::integer as qty,
    sum(gross) as gross,
    sum(net) as net
from {{ ref('fact_sales') }}
group by sold_on, region
