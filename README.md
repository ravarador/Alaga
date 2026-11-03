# Childcare Platform

Childcare management platform for Ontario centres: attendance and live ratios, daily reports, family messaging, billing with CWELCC rules, and compliance records. See the product and build plans for scope and milestones.

The product name shown in the apps is a placeholder kept in `src/Childcare.Shared/Product.cs`; change it there once a name is chosen.

## Stack

.NET 10 LTS · ASP.NET Core · Blazor · .NET MAUI Blazor Hybrid · .NET Aspire · Azure SQL · Azure Canada Central

## Solution layout

| Project | What it is |
| --- | --- |
| `src/Childcare.AppHost` | .NET Aspire host. Start this one: it runs the API and web app and opens the Aspire dashboard. |
| `src/Childcare.ServiceDefaults` | Shared Aspire defaults: health checks, OpenTelemetry, service discovery, resilience. |
| `src/Childcare.Api` | ASP.NET Core backend. Every app talks to this. |
| `src/Childcare.Data` | EF Core database model (`ChildcareDbContext`) and migrations. |
| `src/Childcare.MigrationService` | Runs at each start: brings the database up to date, records the start, then exits. The API waits for it. |
| `src/Childcare.Web` | Blazor Web App for owners, directors and billing. |
| `src/Childcare.Shared` | Razor class library of pages and components shared by Web and Mobile. |
| `src/Childcare.Mobile` | .NET MAUI Blazor Hybrid app (educator and family modes) for Android, iOS and Windows. |
| `tests/Childcare.UnitTests` | Fast tests with no Docker: formatting rules, the landing and status page components (bUnit), and the API contract. |
| `tests/Childcare.Tests` | Integration and browser tests. Starts the whole Aspire app with a real SQL Server container and clicks through it in Chromium (Playwright). |

`Childcare.slnx` holds everything. `Childcare.Server.slnf` holds everything except the MAUI app, for machines without the MAUI workload (and for CI).

## Prerequisites

- .NET 10 SDK
- Visual Studio 2026 with the "ASP.NET and web development" and ".NET Multi-platform App UI development" workloads, or VS Code with C# Dev Kit
- Docker Desktop with WSL 2, running, for the SQL Server database
- A trusted HTTPS dev certificate: `dotnet dev-certs https --trust`

## Run it

```bash
dotnet run --project src/Childcare.AppHost
```

Or open `Childcare.slnx` in Visual Studio, set `Childcare.AppHost` as the startup project, and press F5. The console prints a link to the Aspire dashboard, which lists the `sql` server, the `childcaredb` database, `migrations` (it shows Finished once the database is up to date), `api` and `web`. Open the `web` link to see the landing page; its **System status** link (`/status`) shows the build version and the API and database status. The mobile app opens straight on the status page.

The database keeps its data in a Docker volume, so stopping and restarting keeps it: the status page's "Started N times" count goes up by one each start. Aspire creates the SQL Server password on the first run and saves it in the AppHost's user secrets; if you delete those secrets, also delete the `childcare.apphost-…-sql-data` volume in Docker Desktop so they match again.

## Change the database

Edit the model in `src/Childcare.Data`, then add a migration. It is applied automatically the next time you start the AppHost.

```bash
dotnet tool install --global dotnet-ef   # once
dotnet ef migrations add <Name> --project src/Childcare.Data
```

## Test it

```bash
dotnet test Childcare.Server.slnf
```

Docker must be running. The integration tests start SQL Server with an empty database (and remove any test volume afterwards), so they never touch your development data. The first run downloads Chromium for the browser tests. To run only the fast tests: `dotnet test tests/Childcare.UnitTests`.
