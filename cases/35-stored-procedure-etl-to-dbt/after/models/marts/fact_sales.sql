{{ config(
    pre_hook="delete from {{ this }} where {{ in_window('sold_on') }}"
) }}

with lines as (
    select
        line_id, sold_on, store, region, article, article_group, qty, gross::numeric(12,2) as gross, vat_rate,
        -- v_net was declared numeric(12,2): the procedure rounded here, in the declaration
        (gross / (1 + vat_rate / 100))::numeric(12,2) as net
    from {{ ref('stg_sales_lines') }}
    where reject_reason is null
)

select *, (gross - net)::numeric(12,2) as vat from lines
