-- Lines of an article the article table does not know are booked as SONSTIGE at 19 %, as they always were.
-- Now somebody is told.
{{ config(severity='warn') }}
select article, count(*) as lines
from {{ ref('stg_sales_lines') }}
where not article_known and reject_reason is null
group by article
