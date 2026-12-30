-- The two tables used to change in one transaction. Now a test says that they agree.
with from_lines as (
    select sold_on as day, region, count(*) as lines, sum(gross) as gross, sum(net) as net
    from {{ ref('fact_sales') }} where {{ in_window('sold_on') }} group by 1, 2
),
from_table as (
    select day, region, lines, gross, net from {{ ref('agg_daily_revenue') }} where {{ in_window('day') }}
)
(select * from from_lines except select * from from_table)
union all
(select * from from_table except select * from from_lines)
