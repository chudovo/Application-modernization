-- The database as the old application left it. Hibernate 5 created these objects years ago;
-- nobody wrote this file by hand, it is a dump of what is there.
drop table if exists order_lines;
drop table if exists orders;
drop sequence if exists hibernate_sequence;

create sequence hibernate_sequence start 2000 increment 1;

create table orders (
    id         bigint       primary key,
    number     varchar(20)  unique,
    customer   varchar(100) not null,
    status     varchar(20)  not null,
    created_at timestamp    not null
);

create table order_lines (
    id         bigint         primary key,
    order_id   bigint         not null references orders (id),
    sku        varchar(40)    not null,
    quantity   integer        not null,
    unit_price numeric(12, 2) not null
);

-- Rows written by the old application. Its server runs in Europe/Berlin,
-- and created_at holds what the application wrote: local time.
insert into orders values (1001, 'A-1001', 'Nordwind GmbH', 'SHIPPED', '2024-03-05 10:30:00');
insert into orders values (1002, 'A-1002', 'Nordwind GmbH', 'NEW',     '2024-07-15 14:05:00');
insert into orders values (1003, 'A-1003', 'Hafen & Söhne', 'NEW',     '2024-11-29 08:15:30');

insert into order_lines values (1004, 1001, 'BOLT-M8',  100,    0.12);
insert into order_lines values (1005, 1001, 'NUT-M8',   100,    0.08);
insert into order_lines values (1006, 1001, 'DRILL-18V',  1, 1214.50);
insert into order_lines values (1007, 1002, 'SAW-210',    2,  349.00);
insert into order_lines values (1008, 1003, 'GLOVES-L',  12,    4.95);
