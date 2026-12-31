-- The database of the shop as it stands: one database, the application writes every table.
-- shipping, loyalty and mail are parts of the same application; their tables have schemas of their own
-- and nothing else.
drop schema if exists shop, shipping, loyalty, mail cascade;

create schema shop authorization shop;
create schema shipping authorization shop;
create schema loyalty authorization shop;
create schema mail authorization shop;
set role shop;

create table shop.orders (
    id            bigint generated always as identity primary key,
    customer_id   integer not null,
    email         text not null,
    iban          text not null,                 -- direct debit; nobody outside accounting may see it
    status        text not null default 'new' check (status in ('new', 'cancelled')),
    address       text not null,
    instructions  text not null default '',      -- for the driver
    remark        text not null default '',      -- internal, for the desk
    total         numeric(10,2) not null,
    deliver_on    date not null,
    archived      boolean not null default false,
    created_at    timestamp not null default now()
);

create table shop.order_lines (
    order_id  bigint not null references shop.orders on delete cascade,
    line_no   integer not null,
    article   text not null,
    qty       integer not null check (qty > 0),
    price     numeric(10,2) not null,
    primary key (order_id, line_no)
);

-- the application logs who did what; nobody outside reads it
create table shop.audit_log (
    id     bigint generated always as identity primary key,
    entry  text not null
);

create table shipping.shipments (
    order_id      bigint primary key,
    status        text not null check (status in ('open', 'cancelled')),
    address       text not null,
    instructions  text not null,
    deliver_on    date,
    constraint shipments_order_fk foreign key (order_id) references shop.orders on delete cascade
);

create table shipping.shipment_lines (
    order_id  bigint not null references shipping.shipments on delete cascade,
    line_no   integer not null,
    article   text not null,
    qty       integer not null,
    primary key (order_id, line_no)
);

-- turnover per customer in cents; the bonus at the end of the year is computed from it
create table loyalty.accounts (
    customer_id     integer primary key,
    turnover_cents  bigint not null
);

create table loyalty.bookings (
    id           bigint generated always as identity primary key,
    customer_id  integer not null,
    order_id     bigint not null,
    cents        bigint not null
);

-- a mailer sends what is queued here
create table mail.queue (
    id         bigint generated always as identity primary key,
    order_id   bigint not null,
    kind       text not null check (kind in ('confirmation', 'cancellation')),
    recipient  text not null
);
reset role;
