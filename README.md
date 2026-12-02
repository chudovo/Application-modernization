# Application modernization cases

Small, runnable examples of modernizing legacy applications. Each case contains the application before the
change, the application after it, and tests that both versions must pass.

The cases accompany the guides on [legacymodernizationhub.com](https://legacymodernizationhub.com/guides/)
and are maintained by [Chudovo](https://chudovo.com/).

| # | Case | From | To | Write-up |
|---|---|---|---|---|
| 01 | [.NET Framework Web API to .NET 10](cases/01-net-framework-to-net10/) | .NET Framework 4.8, Web API 2, EF6 | .NET 10, ASP.NET Core, EF Core | [EN](https://legacymodernizationhub.com/cases/net-framework-web-api-to-net-10/), [DE](https://legacy-modernisierung.de/fallbeispiele/net-framework-web-api-zu-net-10/) |
| 02 | [WCF service to ASP.NET Core Web API](cases/02-wcf-to-web-api/) | .NET Framework 4.8, WCF, SOAP | .NET 10, REST API, SOAP kept through CoreWCF | [EN](https://legacymodernizationhub.com/cases/wcf-to-aspnet-core-web-api/), [DE](https://legacy-modernisierung.de/fallbeispiele/wcf-zu-aspnet-core-web-api/) |
| 03 | [Xamarin.Forms to .NET MAUI](cases/03-xamarin-forms-to-maui/) | Xamarin.Forms 5 | .NET MAUI on .NET 10 | [EN](https://legacymodernizationhub.com/cases/xamarin-forms-to-net-maui/), [DE](https://legacy-modernisierung.de/fallbeispiele/xamarin-forms-zu-net-maui/) |
| 04 | [.NET MAUI to React Native](cases/04-maui-to-react-native/) | .NET MAUI on .NET 10 | React Native 0.88, Expo SDK 58 | [EN](https://legacymodernizationhub.com/cases/net-maui-to-react-native/), [DE](https://legacy-modernisierung.de/fallbeispiele/net-maui-zu-react-native/) |
| 05 | [Entity Framework 6 to EF Core](cases/05-ef6-to-ef-core/) | Entity Framework 6.5, SQL Server | EF Core 10, same database | [EN](https://legacymodernizationhub.com/cases/entity-framework-6-to-ef-core/), [DE](https://legacy-modernisierung.de/fallbeispiele/entity-framework-6-zu-ef-core/) |
| 06 | [Strangler Fig: one service out of a monolith](cases/06-strangler-fig/) | ASP.NET Core monolith, one database | gateway (YARP), monolith, catalog service | [EN](https://legacymodernizationhub.com/cases/strangler-fig-pattern-example/), [DE](https://legacy-modernisierung.de/fallbeispiele/strangler-fig-muster-beispiel/) |
| 07 | [Zero-downtime schema change (expand and contract)](cases/07-zero-downtime-schema-change/) | PostgreSQL, money as floating point | integer cents, changed under load | [EN](https://legacymodernizationhub.com/cases/zero-downtime-schema-change-expand-contract/), [DE](https://legacy-modernisierung.de/fallbeispiele/schemaaenderung-ohne-downtime-expand-contract/) |
| 08 | [ASP.NET MVC 5 to ASP.NET Core MVC](cases/08-aspnet-mvc5-to-aspnet-core-mvc/) | ASP.NET MVC 5.3, .NET Framework 4.8, IIS | ASP.NET Core MVC, .NET 10, Kestrel | [EN](https://legacymodernizationhub.com/cases/aspnet-mvc-5-to-aspnet-core-mvc/), [DE](https://legacy-modernisierung.de/fallbeispiele/aspnet-mvc-5-zu-aspnet-core-mvc/) |
| 09 | [Containerizing a Windows-hosted service](cases/09-containerize-a-windows-hosted-service/) | a service on one Windows server | a Linux container: non-root, read-only, replaceable | [EN](https://legacymodernizationhub.com/cases/containerizing-a-legacy-net-service/), [DE](https://legacy-modernisierung.de/fallbeispiele/legacy-net-dienst-containerisieren/) |
| 10 | [Transactional outbox](cases/10-transactional-outbox/) | save to the database, then publish to the broker | outbox table, relay, idempotent consumer (PostgreSQL, RabbitMQ) | [EN](https://legacymodernizationhub.com/cases/transactional-outbox-pattern-example/), [DE](https://legacy-modernisierung.de/fallbeispiele/transactional-outbox-muster-beispiel/) |
| 11 | [SQL Server to PostgreSQL](cases/11-sql-server-to-postgresql/) | data access code and data on SQL Server 2022 | the same on PostgreSQL 17, data copied and verified | [EN](https://legacymodernizationhub.com/cases/sql-server-to-postgresql-migration/), [DE](https://legacy-modernisierung.de/fallbeispiele/sql-server-zu-postgresql-migration/) |
| 12 | [AngularJS to Angular](cases/12-angularjs-to-angular/) | AngularJS 1.8.3 | Angular 22, standalone components and signals | [EN](https://legacymodernizationhub.com/cases/angularjs-to-angular-migration/), [DE](https://legacy-modernisierung.de/fallbeispiele/angularjs-zu-angular-migration/) |
| 13 | [Saga instead of a database transaction](cases/13-saga-instead-of-distributed-transaction/) | one transaction in a monolith | three services, a saga with compensations (PostgreSQL) | [EN](https://legacymodernizationhub.com/cases/saga-pattern-example/), [DE](https://legacy-modernisierung.de/fallbeispiele/saga-muster-beispiel/) |
| 14 | [Session state to Redis](cases/14-session-state-to-redis/) | a shop with its state in the memory of one process | the same shop on any number of instances, state in Redis | [EN](https://legacymodernizationhub.com/cases/session-state-to-redis/), [DE](https://legacy-modernisierung.de/fallbeispiele/session-state-nach-redis/) |
| 15 | [Java 8 and Spring Boot 2 to Java 21 and Spring Boot 3](cases/15-java-8-spring-boot-2-to-java-21-spring-boot-3/) | an order service on Java 8, Spring Boot 2.7 and Hibernate 5 | the same service on Java 21, Spring Boot 3.5 and Hibernate 6, on the existing database | [EN](https://legacymodernizationhub.com/cases/spring-boot-2-to-spring-boot-3-migration/), [DE](https://legacy-modernisierung.de/fallbeispiele/spring-boot-2-zu-spring-boot-3-migration/) |
| 16 | [Windows service to Worker Service in a container](cases/16-windows-service-to-worker-service/) | a folder-watching Windows service on .NET Framework 4.8 | a .NET 10 Worker Service in a Linux container, same files in and out | [EN](https://legacymodernizationhub.com/cases/windows-service-to-worker-service-container/), [DE](https://legacy-modernisierung.de/fallbeispiele/windows-dienst-zu-worker-service-container/) |

## License

MIT. See [LICENSE](LICENSE).
