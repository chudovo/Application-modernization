-- What the finished version adds to the database, in this order, before the new application is released.

-- 1. The outbox. The application inserts a row and deletes it in the same transaction.
create table shop.outbox (
    id             uuid primary key default gen_random_uuid(),
    aggregatetype  text not null,
    aggregateid    text not null,
    type           text not null,
    payload        jsonb not null
);
alter table shop.outbox owner to shop;

-- 2. A publication for this one table and for inserts only, and a role that may read nothing else.
create publication shop_outbox for table shop.outbox with (publish = 'insert');
grant usage on schema shop to cdc;
grant select on shop.outbox to cdc;

-- 3. The slot, before the first event is written. A row that is inserted and deleted in one transaction is in
--    no snapshot. Whatever the application writes before the slot exists is gone.
select pg_create_logical_replication_slot('shop_outbox', 'pgoutput');

-- 4. Every consumer remembers which events it has handled, in the transaction that handles them.
create table shipping.processed (event_id uuid primary key);
create table loyalty.processed (event_id uuid primary key);
create table mail.processed (event_id uuid primary key);
alter table shipping.processed owner to shipping;
alter table loyalty.processed owner to loyalty;
alter table mail.processed owner to mail;

-- 5. Orders shipping does not take are parked here, and the consumer goes on.
create table shipping.rejected (
    event_id  uuid primary key,
    order_id  bigint not null,
    reason    text not null
);
alter table shipping.rejected owner to shipping;
