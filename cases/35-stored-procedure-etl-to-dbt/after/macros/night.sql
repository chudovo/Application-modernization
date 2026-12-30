{# The day a run works on: --vars '{day: 2026-11-02}', or yesterday. #}
{% macro day() -%}
    '{{ var("day", (modules.datetime.date.today() - modules.datetime.timedelta(days=1)).isoformat()) }}'::date
{%- endmacro %}

{# Stores deliver late and correct what they have sent: every night works on the last three days. #}
{% macro in_window(column) -%}
    {{ column }} between {{ day() }} - 2 and {{ day() }}
{%- endmacro %}
