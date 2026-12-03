# Case 17: A modular monolith

A shop in one ASP.NET Core process with one PostgreSQL database: catalog, orders and billing. The code is sorted
by layer, every service reads and writes every table, and nothing can be changed without reading all of it. The
usual answer is microservices. This case takes the step that comes before that, and that is often enough: the
same process and the same database, cut into three modules with boundaries that the compiler and the database
enforce.

Three versions, and one HTTP contract of 24 scenarios that does not know which of them answers:

| | Monolith | First split | Modular monolith |
|---|---|---|---|
| Deployed as | one process | one process | one process |
| Projects | 1 | 5 | 5 |
| Database | one schema, one login | a schema and a login per module | a schema and a role per module, one login |
| Transactions | one per request | one per module | one per request, shared by the modules |
| Foreign keys between the areas | 3 | 0 | 0 |
| Contract, 24 scenarios | 24 | 20 | 24 |
| SQL commands to list 20 orders | 1 | 61 | 2 |

The first split has clean boundaries and four failing scenarios. It lost what the monolith got for free from its
single transaction and its foreign keys. The finished version keeps the boundaries and gets both back.

## Layout

```
database/before.sql        the monolith: one schema, foreign keys across everything
database/roles.sql         a database role per module, and the login of the application
database/catalog.sql       one script per module: its schema, its tables, its grants
database/orders.sql
database/billing.sql
before/Shop.Before/        the monolith
attempt/                   the first split: Shop.Attempt.Catalog, .Billing, .Orders, .Platform, .Host
after/Shop.Platform/       the unit of work shared by the modules, in-process events
after/Shop.Catalog/        a module: public contracts in Contracts/, everything else internal
after/Shop.Billing/
after/Shop.Orders/
after/Shop.Host/           the process: names the modules, has no logic
tests/Shop.Tests/          the contract, boundary tests, each module alone, measurements
```

## What a module is here

- **An assembly.** Its public types are the interfaces and records in the `Contracts` namespace and one static
  class that registers the module. Services, endpoints and SQL are `internal`.
- **A direction.** `Shop.Orders` references `Shop.Catalog` and `Shop.Billing`. Those two reference no module. The
  two places where the monolith called the other way round are turned around: the catalog asks an interface it
  defines itself whether a product is in use (`IProductDeletionGuard`, implemented by orders), and billing
  publishes an event when an invoice is paid (`InvoicePaid`, handled by orders).
- **A schema and a database role.** `orders_module` has rights on the schema `orders` and on nothing else. There
  is no foreign key from one schema into another.

## The first split, and what it lost

The first split has all of the above. Each module opens its own connection and commits its own transactions,
the way separate `DbContext` classes or separate connection strings would. The foreign keys that crossed a
boundary were dropped. The join with the products table became a call to the catalog.

| Scenario | First split | Cause |
|---|---|---|
| An order over the credit limit is refused and changes nothing | 3 chairs are gone from stock, no order | the catalog committed the reservation before billing refused |
| An order of an unknown customer is refused and changes nothing | 1 chair is gone | the same |
| Ten orders at once against one credit limit leave one order | 1 order for 2 chairs, 10 chairs gone | the same: four refused orders kept their chairs, then the shelf was empty |
| A product that was ordered cannot be deleted | deleted; the order shows `(deleted product)` | the rule was a foreign key, and the key is gone |

Not a failing scenario, but measured: listing the 20 orders of a customer (3 lines each) takes 61 SQL commands
instead of 1, one for every order line.

## The finished version

**One transaction for all modules.** `UnitOfWork` in `Shop.Platform` holds one connection and one transaction for
the request. A module never sees them. It gets a `ModuleDb`, and every statement sent through it runs under the
role of that module: the unit of work puts `SET LOCAL ROLE orders_module` in front of the statement, in the same
round trip, whenever the module changes. If billing refuses the invoice, the reservation in the catalog is rolled
back with the order, as in the monolith. No saga, no outbox: that is the price of separate databases
([case 13](../13-saga-instead-of-distributed-transaction/), [case 10](../10-transactional-outbox/)), and a modular
monolith does not have to pay it yet.

**The role comes from the assembly.** A module asks for its database with `work.For<Marker>()`, where `Marker` is
an internal type of its own. The role is derived from the assembly of that type. Another module cannot name the
type: `work.For<Shop.Catalog.Marker>()` inside `Shop.Orders` is compiler error CS0122.

**The rule the foreign key carried is asked for.** Before deleting a product, the catalog asks every registered
`IProductDeletionGuard`. Orders registers one. The catalog still has no reference to orders.

**Names in one call.** `ICatalog.NamesAsync` takes all SKUs at once: 2 commands for any number of orders.

## Run it

You need the .NET 10 SDK and a PostgreSQL server. With Docker:

```bash
docker run -d -e POSTGRES_PASSWORD=local_dev_only -p 54320:5432 postgres:17
```

```bash
dotnet test tests/Shop.Tests --filter "Category!=FirstSplit"     # everything that has to pass
dotnet test tests/Shop.Tests --filter "Category=FirstSplit"      # the contract against the first split: 4 of 24 fail
```

Another server: set `SHOP_PG`. The tests create and drop their own databases. They also create four roles on the
server (`catalog_module`, `orders_module`, `billing_module`, `shop_app`) and leave them there.

## What is verified, and what is not

| Check | Where | Result |
|---|---|---|
| Contract of 24 scenarios, monolith | CI, PostgreSQL 17 | 24 / 24 |
| Contract of 24 scenarios, modular monolith | CI | 24 / 24 |
| Contract of 24 scenarios, first split | CI, a job of its own | 20 / 24 |
| Boundary tests: references between assemblies, public types, foreign keys, rights of the four roles on the five tables, a join into another schema | CI | 11 / 11 |
| Each module started alone, on a database with only its schema | CI | 3 / 3 |
| What the first split does in the failing scenarios | CI | 3 / 3 |
| SQL commands per request, all three versions | CI | see below |

| SQL commands | Monolith | First split | Modular monolith |
|---|---|---|---|
| Place an order of 3 lines | 12 | 9 | 9 |
| Read one order | 1 | 4 | 2 |
| List 20 orders of 3 lines each | 1 | 61 | 2 |
| Pay an invoice | 4 | 4 | 4 |

Two things were tried by hand and are not part of the test run. With the monolith's join put back into the orders
module (`JOIN catalog.products`), the code compiles and 12 of the 24 scenarios fail with PostgreSQL error 42501,
permission denied. And `work.For<Shop.Catalog.Marker>()` inside `Shop.Orders` does not compile (CS0122).

Not verified:

- **The role switch is a guard rail, not a security boundary.** The application logs in as one user who may switch
  to any module role. It stops a query written by mistake, for example a join into another schema. It does not
  stop code that sends `SET ROLE` itself. The same goes for `internal`: reflection gets past it.
- **Extracting a module.** The module-alone tests show that each module starts with only its own schema and with
  stand-ins for its neighbours. Nobody moved a module into a process of its own here. That step is
  [case 06](../06-strangler-fig/), and the shared transaction is exactly what would have to be replaced then.
- **Migrating a live database.** The monolith and the modular version each start from an empty database with demo
  data. Moving existing tables into schemas (`ALTER TABLE ... SET SCHEMA`) and dropping the foreign keys on a
  running system is not part of this case.
- **Performance.** SQL commands are counted, not timed. The modular monolith needs 2 commands where the monolith
  needs 1 to read orders; on a real network that is one more round trip per request. Commits are not counted;
  the first split commits once per module call on top of the numbers above.
- **Reports across modules.** There is no query in this shop that needs the tables of all three modules at once,
  such as revenue by product category. In a real system there always is one, and it needs a decision: a read
  model, a reporting schema, or calls to several contracts.
- **Size.** Three modules and five tables. The boundaries of a real monolith are not this obvious, and finding
  them is most of the work.

## Write-up

- English: https://legacymodernizationhub.com/cases/modular-monolith-example/
- German: https://legacy-modernisierung.de/fallbeispiele/modularer-monolith-beispiel/
