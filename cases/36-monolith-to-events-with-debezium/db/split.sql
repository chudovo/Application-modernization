-- What both pipeline versions need before the three parts can run outside the application:
-- each part owns its tables, and the foreign key to the orders of the shop is gone.
alter table shipping.shipments drop constraint shipments_order_fk;
alter schema shipping owner to shipping;
alter table shipping.shipments owner to shipping;
alter table shipping.shipment_lines owner to shipping;
alter schema loyalty owner to loyalty;
alter table loyalty.accounts owner to loyalty;
alter table loyalty.bookings owner to loyalty;
alter schema mail owner to mail;
alter table mail.queue owner to mail;
