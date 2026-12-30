select store, valid_from, count(*) as entries
from {{ source('src', 'store_region') }}
group by store, valid_from
having count(*) > 1
