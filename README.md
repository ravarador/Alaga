# Childcare Platform

Childcare management platform for Ontario centres: attendance and live ratios, daily reports, family messaging, billing with CWELCC rules, and compliance records. See the product and build plans for scope and milestones.

## Stack

.NET 10 LTS · ASP.NET Core · Blazor · .NET MAUI Blazor Hybrid · .NET Aspire · Azure SQL · Azure Canada Central

## Solution layout

| Project | What it is |
| --- | --- |
| `src/Childcare.AppHost` | .NET Aspire host. Start this one: it runs the API and web app and opens the Aspire dashboard. |
| `src/Childcare.ServiceDefaults` | Shared Aspire defaults: health checks, OpenTelemetry, service discovery, resilience. |
| `src/Childcare.Api` | ASP.NET Core backend. Every app talks to this. |
| `src/Childcare.Web` | Blazor Web App for owners, directors and billing. |
| `src/Childcare.Shared` | Razor class library of pages and components shared by Web and Mobile. |
| `src/Childcare.Mobile` | .NET MAUI Blazor Hybrid app (educator and family modes) for Android, iOS and Windows. |
| `tests/Childcare.Tests` | Automated tests. Starts the whole Aspire app and checks each service responds. |

`Childcare.slnx` holds everything. `Childcare.Server.slnf` holds everything except the MAUI app, for machines without the MAUI workload (and for CI).

## Prerequisites

- .NET 10 SDK
- Visual Studio 2026 with the "ASP.NET and web development" and ".NET Multi-platform App UI development" workloads, or VS Code with C# Dev Kit
- Docker Desktop with WSL 2 (needed once the database is added in Milestone 0.1)
- A trusted HTTPS dev certificate: `dotnet dev-certs https --trust`

## Run it

```bash
dotnet run --project src/Childcare.AppHost
```

Or open `Childcare.slnx` in Visual Studio, set `Childcare.AppHost` as the startup project, and press F5. The console prints a link to the Aspire dashboard, which lists the `api` and `web` resources.

## Test it

```bash
dotnet test Childcare.Server.slnf
```
