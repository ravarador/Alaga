# Alaga

Alaga (Tagalog for "care") is childcare management software for centres in Ontario and Alberta: attendance and live ratios, daily reports, family messaging, billing by each province's rules, and compliance records. See the product and build plans for scope and milestones.

The product name shown in the apps is kept in one place, `src/Alaga.Shared/Product.cs`.

## Stack

.NET 11 · ASP.NET Core · Blazor · .NET MAUI Blazor Hybrid · .NET Aspire · Azure SQL · Azure Canada Central

## Solution layout

| Project | What it is |
| --- | --- |
| `src/Alaga.AppHost` | .NET Aspire host. Start this one: it runs the API and web app and opens the Aspire dashboard. |
| `src/Alaga.ServiceDefaults` | Shared Aspire defaults: health checks, OpenTelemetry, service discovery, resilience. |
| `src/Alaga.Api` | ASP.NET Core backend. Every app talks to this. |
| `src/Alaga.Data` | EF Core database model (`AlagaDbContext`) and migrations. |
| `src/Alaga.MigrationService` | Runs at each start: brings the database up to date, records the start, then exits. The API waits for it. |
| `src/Alaga.Web` | Blazor Web App for owners, directors and billing. It also serves the public website (`wwwroot/site`) at `/`, `/day`, `/rules`, `/alberta`, `/billing` and `/start`, and the demo at `/demo`. |
| `src/Alaga.Shared` | Razor class library of pages and components shared by Web and Mobile. |
| `src/Alaga.Mobile` | .NET MAUI Blazor Hybrid app: the classroom tablet for Android (Milestone 1.7). iOS comes with the TestFlight build. |
| `site` | Source of the public website: six pages, their shared look (`site.css`) and script (`site.js`), the demo (`demo`), and `build.py`, which writes them all into the web app. |
| `tests/Alaga.UnitTests` | Fast tests with no Docker: formatting rules, the status page component (bUnit), the website's pages and links, the demo's numbers against the app's rules, and the API contract. |
| `tests/Alaga.Tests` | Integration and browser tests. Starts the whole Aspire app with a real SQL Server container and clicks through it in Chromium (Playwright). |

`Alaga.slnx` holds everything. `Alaga.Server.slnf` holds everything except the MAUI app, for machines without the MAUI workload (and for CI).

## Prerequisites

- .NET 11 SDK (11.0.101 or later, which has the December 2026 security fixes; `global.json` pins the band)
- Visual Studio 2026 with the "ASP.NET and web development" and ".NET Multi-platform App UI development" workloads, or VS Code with C# Dev Kit
- Docker Desktop with WSL 2, running, for the SQL Server database
- A trusted HTTPS dev certificate: `dotnet dev-certs https --trust`

## Run it

```bash
dotnet run --project src/Alaga.AppHost
```

Or open `Alaga.slnx` in Visual Studio, set `Alaga.AppHost` as the startup project, and press F5. The console prints a link to the Aspire dashboard, which lists the `sql` server, the `alagadb` database, `migrations` (it shows Finished once the database is up to date), `api` and `web`. Open the `web` link to see the website; the **System status** link in its footer (`/status`) shows the build version and the API and database status.

The database keeps its data in a Docker volume, so stopping and restarting keeps it: the status page's "Started N times" count goes up by one each start. Aspire creates the SQL Server password on the first run and saves it in the AppHost's user secrets; if you delete those secrets, also delete the `alaga.apphost-…-sql-data` volume in Docker Desktop so they match again.

## The Android app

The app is the classroom tablet: a director sets it up once with the website's address, their
email and password, and the centre; staff then unlock it with their PIN, with or without a
connection. It needs the MAUI workload and the Android SDK:

```bash
dotnet workload install maui-android
dotnet build src/Alaga.Mobile -f net11.0-android -t:InstallAndroidDependencies -p:AndroidSdkDirectory=<folder> -p:AcceptAndroidSdkLicenses=True   # once
dotnet build src/Alaga.Mobile -f net11.0-android -p:AlagaSite=https://<your website>
```

`AlagaSite` is only the address the setup screen offers; a director can type another. The website
must be on HTTPS with a certificate the tablet trusts (staging, for example): the app refuses
plain HTTP, since the director's password and the tablet's credential go to it. Android doesn't
trust your PC's self-signed development certificate (Microsoft Learn, "Connect to local web
services from Android emulators and iOS simulators"), and the app doesn't bypass that check, so
try it against staging.

The tablet needs Android 7 or later, and Android System WebView 94 or later (from September 2021): it
draws the app's screens, and with an older one the app only says to update it. Both "Android System
WebView" and "Google Chrome" are updated in the Play Store. Microsoft supports only the current version
(Microsoft Learn, "ASP.NET Core Blazor supported platforms"); the classroom screens also have styles for
one that doesn't know today's CSS. The app takes the time from the tablet, and says when its clock is wrong.

Push notifications (a family's message reaches the centre's tablets, even locked or closed) go
through Firebase Cloud Messaging. The app's Firebase settings are in
`src/Alaga.Mobile/Platforms/Android/google-services.json`, in the repository: Firebase's
documentation ("Learn about using and managing API keys for Firebase") says API keys for Firebase
services are OK in checked-in config files. The website needs the project's service account key,
which is secret and stays on the server: `deploy/README.md`, step 6c. Without it, development
keeps the pushes it would send at `/dev/pushes.json`, and other environments skip them.

## Test logins

A development database starts with a demo organisation, **Sunrise Childcare (demo)**, its centre **Sunrise Main Street**, and one login per role. Every one uses the password `Alaga-Demo-2026`. Sign in at `/signin` on the `web` link; the app's pages, starting at `/app`, need a sign-in, while the website and `/status` stay open to everyone.

| Login | Role | Covers |
| --- | --- | --- |
| `owner@demo.alaga.test` | Owner | The whole organisation |
| `director@demo.alaga.test` | Director | Sunrise Main Street |
| `educator@demo.alaga.test` | Educator | Sunrise Main Street |
| `billing@demo.alaga.test` | Billing admin | The whole organisation |
| `parent@demo.alaga.test` | Parent | Sunrise Main Street |
| `regional@demo.alaga.test` | Regional manager | Sunrise Main Street and Sunrise Lakeshore (the demo organisation also has Sunrise Hillside, which they don't see) |
| `owner@maple.alaga.test` | Owner | A second organisation, **Maple Grove Child Care (demo)**, with its centre **Maple Grove West**. Sign in with it to check that one organisation never sees another's data. |
| `owner@calgary.alaga.test` | Owner | **Prairie Sky Childcare (demo)**, an organisation in Alberta, with its centre **Prairie Sky Calgary** |
| `director@calgary.alaga.test` | Director | Prairie Sky Calgary |
| `educator@calgary.alaga.test` | Educator | Prairie Sky Calgary |
| `parent@calgary.alaga.test` | Parent | Prairie Sky Calgary: Poppy's mother |

Prairie Sky Calgary follows Alberta's rules and starts with sample children, staff, shifts, and attendance since the first of last month. It has a price list, last month's and this month's invoices with what families paid, and next month's still to send. A few things are left to follow up, so each Alberta page has something to show. On its classroom tablet, Caleb Ross unlocks with PIN 1357.

The migration service adds whichever of these are missing each time it starts, and never changes or removes them. For Prairie Sky Calgary it also fills in the open days since the last start, leaving alone any day someone has used, and the invoices of last month and this one, unless someone has sent any for that month or made a price list of their own. The lists live in `src/Alaga.Data/Demo`: `DemoData.cs`, `CalgaryDemoData.cs` and `CalgaryDemoBilling.cs`. They're added when `DemoData:Enabled` is true, which is the default in Development; Production never gets them, whatever the setting says.

## Change the website

Edit the pages in `site/src`, or `site/site.css` and `site/site.js`, then rebuild the web app's copy and commit both:

```bash
python site/build.py
```

It puts the shared header, footer and pilot section into each page and writes them to `src/Alaga.Web/wwwroot/site`. `python site/build.py preview` writes a stand-alone copy with relative links to `site/out` instead, for previewing without the app.

The pilot form doesn't send anything yet: it tells the visitor that applications aren't open.

### The demo

`/demo` is one made-up day at a childcare centre, which a visitor sees as each of the people there without signing in: Sunrise Main Street in Toronto, or Prairie Sky Calgary. A switch at the top changes between them. The page opens on the province the home page shows first, by the visitor's time zone; `/demo#ontario` and `/demo#alberta` open on one of them. It runs wholly in the browser: it isn't connected to the app or the database, keeps nothing, and starts again when the page is loaded. Its source is in `site/demo`: `page.html`, `style.css`, and a script in several files, which `build.py` joins in the order of its `DEMO` list. It leaves out the notes on lines of their own, because they name files of the app's code and anyone can read what the website serves. After a change, run `python site/build.py` and commit both.

- `alberta.js` and `ontario.js` have all that is only one province's: the centres, rooms, children and staff, the rules, and the words that go with them. The other files ask the one on the screen, `P`.
- `seed.js` has how the day starts, `engine.js` what each action does, and `mail.js` the emails, in the app's words.
- `office1.js` to `office3.js`, `safety.js`, `records.js`, `tablet.js` and `family.js` draw the screens. `stories.js` has "Things to try", and `shell.js` the bar at the top and the people.
- When a screen or a rule changes in the app, change it here too. `PublicDemoTests` fails when a number it goes by no longer agrees with the app, such as a ratio, a limit on fees, a holiday or the hours to report a serious occurrence, and when a sentence about Ontario's rules isn't the app's.
- The demo's day is today, or the next day the centre is open, and never later than the province's `lastDay`: the rules in the demo hold only until then.

## Change the database

Edit the model in `src/Alaga.Data`, then add a migration. It is applied automatically the next time you start the AppHost.

```bash
dotnet tool install --global dotnet-ef   # once
dotnet ef migrations add <Name> --project src/Alaga.Data
```

## Test it

```bash
dotnet test Alaga.Server.slnf
```

Docker must be running. The integration tests start SQL Server with an empty database (and remove any test volume afterwards), so they never touch your development data. The first run downloads Chromium for the browser tests. To run only the fast tests: `dotnet test tests/Alaga.UnitTests`.
