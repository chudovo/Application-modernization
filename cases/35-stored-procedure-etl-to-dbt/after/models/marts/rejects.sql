{{ config(
    pre_hook="delete from {{ this }} where night = {{ day() }}"
) }}

select {{ day() }} as night, line_id, reject_reason as reason
from {{ ref('stg_sales_lines') }}
where reject_reason is not null
