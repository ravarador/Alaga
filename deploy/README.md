# The staging server

Staging is a private copy of Alaga on your own Windows server, in IIS (decision 2026-12-02). Each
time CI passes on `main`, GitHub publishes the build and a GitHub Actions runner on the server
installs it: it takes the site offline for a moment, updates the database, puts the new files in
place and checks that the site answers. You never copy files by hand.

Staging holds **demo data only**: the demo organisations and the test logins, which share one
password. Anyone who finds the address can sign in to that demo data, so never put real children's
or families' records on staging.

## What was tested, and what wasn't

Tested in the pull requests that added these (#17 for deploys, #19 for backups), on Linux:

- The build publishes for Windows, and each site's `web.config` sets `ASPNETCORE_ENVIRONMENT` to
  `Staging`.
- The deploy script (`Deploy-Alaga.ps1`) in Windows PowerShell 5.1 on a Windows runner and in
  PowerShell 7 on Linux, with stand-ins for IIS and the migrator: it replaces the build, keeps the
  server's settings and logs, migrates while the sites are offline, puts the old build back online
  if the migration fails, refuses to start when a settings file is missing, and checks the status
  pages (`tests/Deploy/Deploy-Alaga.Tests.ps1`).
- The real apps in `Staging` against SQL Server 2022, with the settings files below and the
  database permissions from step 3 (SQL logins standing in for the Windows accounts): the migrator
  created the schema and the test logins, the API and status page reported the database as
  connected, and a test login signed in, added a centre and saw it in the audit log.
- The time in every Canadian time zone on a Windows runner, where .NET reads Windows's own time
  zones (the CI workflow's "time-zones-on-windows" job, from the first Alberta task on).
- The backup script (`Backup-Alaga.ps1`) against SQL Server 2022, as a login with only db_owner
  on the database and dbcreator on the server: it backs up, restores to a copy that opens, drops
  the copy, overwrites the same file on the next run, and fails when the database is missing or
  the restored copy has no migrations (`tests/Deploy/Backup-Alaga.Tests.ps1`).

**Not tested, because there is no Windows server or IIS here:** the IIS and Hosting Bundle install,
the app pools, Windows logins to SQL Server for the app pools and the runner, folder permissions,
the runner's install and service account, WebSockets through IIS, HTTPS, the scheduled backup
workflow itself, and SQL Server Express's default backup folder.

## One-time setup

Do these once, as an administrator on the server.

### 1. IIS and the .NET Hosting Bundle

1. IIS with the **WebSocket Protocol** feature. The website is a Blazor Server app; without
   WebSockets, buttons do nothing.
   - Windows Server (PowerShell as admin): `Install-WindowsFeature Web-Server, Web-WebSockets -IncludeManagementTools`
   - Windows 10 or 11: *Turn Windows features on or off* → Internet Information Services →
     World Wide Web Services → Application Development Features → **WebSocket Protocol**.
2. The **.NET 11 Windows Hosting Bundle**, 11.0.1 or later, from
   https://dotnet.microsoft.com/download/dotnet/11.0. Version 11.0.0 has security holes that Microsoft
   fixed on December 8, 2026; install each later update too.
   The builds are framework-dependent, so a server that still has only the .NET 10 bundle can't
   start them: the deploy then stops at the database step and the previous build keeps running.
   Install it *after* IIS, then restart IIS with `net stop was /y` and `net start w3svc`. You don't
   need the .NET SDK on the server.
3. **Windows's new time zones**, in the security update of October 13, 2026 and every monthly update
   since. On November 1, 2026, Alberta, British Columbia, Manitoba, the Northwest Territories and
   northwestern Ontario stopped changing their clocks, and an older Windows is an hour out there from
   November to March. Run Windows Update until nothing is left to install, then restart the server.
   The first updates with the change, from
   [Microsoft's post about Alberta](https://techcommunity.microsoft.com/blog/dstblog/alberta-2026-time-zone-update-available-now/4564506):

   | Windows | Update |
   | --- | --- |
   | Server 2025 | KB5126646 |
   | Server 2022 | KB5126655 |
   | Server 2019 | KB5126651 |
   | Server 2016 | KB5126868 |
   | 11, versions 24H2 and 25H2 | KB5124010 (September 22 preview) |
   | 11, version 23H2 | KB5126653 |

   Alaga shows centres the right time without it, because it carries its own copy of Canada's time
   zones. SQL Server, Windows's logs and anything else on the server don't.

### 2. SQL Server

Install SQL Server 2022 Express (free) and SQL Server Management Studio, or use a SQL Server you
already have. Express's instance is `localhost\SQLEXPRESS`.

### 3. The GitHub Actions runner

1. On GitHub, open the repository's **Settings → Actions → Runners → New self-hosted runner**,
   pick **Windows**, and run the commands it shows in PowerShell on the server. Put the runner in
   its own folder, such as `C:\actions-runner`, not under `C:\inetpub`.
2. When `config.cmd` asks:
   - for **labels**, enter `alaga-staging`;
   - whether to **run as a service**, answer `Y`.
3. Open **Services** on the server, find the runner's service ("GitHub Actions Runner (...)") and
   note the account in its **Log On As** column. Steps 4 and 5 give that account its permissions.
   It is commonly `NT AUTHORITY\NETWORK SERVICE`, but check, because that wasn't verified here.

### 4. Folders, app pools and sites

PowerShell as admin. Replace the runner's account if step 3 showed a different one.

```powershell
$runner = 'NT AUTHORITY\NETWORK SERVICE'
foreach ($folder in 'api', 'web', 'migrations') { New-Item -ItemType Directory -Force "C:\inetpub\alaga\$folder" }
# The runner replaces the files on each deploy; the app pools only read them.
icacls C:\inetpub\alaga /grant "${runner}:(OI)(CI)M" /grant "IIS_IUSRS:(OI)(CI)RX"

Import-Module WebAdministration
New-WebAppPool AlagaApi; Set-ItemProperty IIS:\AppPools\AlagaApi managedRuntimeVersion ""
New-WebAppPool AlagaWeb; Set-ItemProperty IIS:\AppPools\AlagaWeb managedRuntimeVersion ""
# IIS's own "Default Web Site" also listens on port 80. If you don't use it, stop it so it
# doesn't take the website's port.
Stop-Website 'Default Web Site'; Set-ItemProperty 'IIS:\Sites\Default Web Site' serverAutoStart False
New-Website -Name AlagaApi -PhysicalPath C:\inetpub\alaga\api -ApplicationPool AlagaApi -Port 5080 -HostHeader localhost
New-Website -Name AlagaWeb -PhysicalPath C:\inetpub\alaga\web -ApplicationPool AlagaWeb -Port 80
```

The API answers only on `localhost:5080`, because only the website calls it and both run on this
server. Each site needs its own app pool: in-process hosting allows one ASP.NET Core app per pool.
Keep each pool's **Load User Profile** at `True` (the default), so sign-ins survive a recycle.

The website's public address and HTTPS come in a later step of Milestone 0.4, once we've settled
the domain and how the server is reached from the internet.

### 5. The database and who may use it

In SSMS, connected to the server as an administrator, run this. It is safe to run again. Replace
`NT AUTHORITY\NETWORK SERVICE` if step 3 showed a different account.

```sql
IF DB_ID(N'alagadb') IS NULL CREATE DATABASE alagadb;
GO
IF SUSER_ID(N'NT AUTHORITY\NETWORK SERVICE') IS NULL CREATE LOGIN [NT AUTHORITY\NETWORK SERVICE] FROM WINDOWS;
IF SUSER_ID(N'IIS APPPOOL\AlagaApi') IS NULL CREATE LOGIN [IIS APPPOOL\AlagaApi] FROM WINDOWS;
IF SUSER_ID(N'IIS APPPOOL\AlagaWeb') IS NULL CREATE LOGIN [IIS APPPOOL\AlagaWeb] FROM WINDOWS;
GO
USE alagadb;
-- The runner runs the migrator, which changes the schema.
IF USER_ID(N'NT AUTHORITY\NETWORK SERVICE') IS NULL CREATE USER [NT AUTHORITY\NETWORK SERVICE] FOR LOGIN [NT AUTHORITY\NETWORK SERVICE];
ALTER ROLE db_owner ADD MEMBER [NT AUTHORITY\NETWORK SERVICE];
-- The nightly backup restores to a copy to prove it works, which needs dbcreator.
ALTER SERVER ROLE dbcreator ADD MEMBER [NT AUTHORITY\NETWORK SERVICE];
-- The API and the website read and write data, and nothing more.
IF USER_ID(N'IIS APPPOOL\AlagaApi') IS NULL CREATE USER [IIS APPPOOL\AlagaApi] FOR LOGIN [IIS APPPOOL\AlagaApi];
ALTER ROLE db_datareader ADD MEMBER [IIS APPPOOL\AlagaApi];
ALTER ROLE db_datawriter ADD MEMBER [IIS APPPOOL\AlagaApi];
IF USER_ID(N'IIS APPPOOL\AlagaWeb') IS NULL CREATE USER [IIS APPPOOL\AlagaWeb] FOR LOGIN [IIS APPPOOL\AlagaWeb];
ALTER ROLE db_datareader ADD MEMBER [IIS APPPOOL\AlagaWeb];
ALTER ROLE db_datawriter ADD MEMBER [IIS APPPOOL\AlagaWeb];
GO
```

The website needs its own access because it reads the database directly for sign-in and every
signed-in page.

### 6. The settings files

Deploys never write settings, so these stay on the server. Create each file in Notepad and save it
with the exact name; in File Explorer, turn on View → File name extensions to make sure it didn't
become `.json.txt`. If your SQL Server isn't `localhost\SQLEXPRESS`, change `Server=` in all three.

`C:\inetpub\alaga\migrations\appsettings.Staging.json` (adds the demo data and test logins):

```json
{
  "ConnectionStrings": {
    "alagadb": "Server=localhost\\SQLEXPRESS;Database=alagadb;Integrated Security=True;TrustServerCertificate=True"
  },
  "DemoData": { "Enabled": true }
}
```

`C:\inetpub\alaga\api\appsettings.Staging.json`:

```json
{
  "ConnectionStrings": {
    "alagadb": "Server=localhost\\SQLEXPRESS;Database=alagadb;Integrated Security=True;TrustServerCertificate=True"
  }
}
```

`C:\inetpub\alaga\web\appsettings.Staging.json`:

```json
{
  "ConnectionStrings": {
    "alagadb": "Server=localhost\\SQLEXPRESS;Database=alagadb;Integrated Security=True;TrustServerCertificate=True"
  },
  "Services": {
    "api": { "http": [ "http://localhost:5080" ] }
  }
}
```

### 6a. The photo folder

Profile photos are kept as files, outside the site's folder so a deploy never replaces them, and
only the website's app pool may read or change them. By default the website uses
`C:\ProgramData\Alaga\photos`. PowerShell as admin:

```powershell
New-Item -ItemType Directory -Force C:\ProgramData\Alaga\photos
# Only the website, administrators and Windows itself; not every user of the server.
icacls C:\ProgramData\Alaga\photos /inheritance:r /grant "IIS AppPool\AlagaWeb:(OI)(CI)M" /grant "Administrators:(OI)(CI)F" /grant "SYSTEM:(OI)(CI)F"
```

To keep them somewhere else, create that folder with the same rights and add
`"Photos": { "Root": "D:\\AlagaPhotos" }` to the website's `appsettings.Staging.json`. The nightly
database backup doesn't include photos: copy this folder with the backups if staging photos matter.
Not tested here: these commands and the app pool's rights were not run on Windows.

### 6b. Email

Until this is set, staging refuses to send email and says so on screen. Any provider that offers
SMTP works. First verify your sending domain with the provider (it gives you SPF and DKIM records
to add at your domain's DNS), then add this to the website's `appsettings.Staging.json`, with the
host, user name and password the provider gives you:

```json
"Email": {
  "Smtp": {
    "Host": "smtp.your-provider.example",
    "Port": 587,
    "Security": "StartTls",
    "Username": "the provider's SMTP user name",
    "Password": "the provider's SMTP password",
    "FromAddress": "noreply@your-domain.example",
    "FromName": "Alaga"
  }
}
```

`Security` is `StartTls` (port 587) or `SslOnConnect` (port 465). The file stays on the server and
the password never goes in the repository. If a setting can't work (for example no `FromAddress`),
the website doesn't start, and the error says which setting. Not tested here: a real provider.

Daily reports sent at a centre's send time carry a link to the report on the family's page only
when the website knows its own public address. Add it to the website's `appsettings.Staging.json`
(without it, those emails say to open Alaga instead; reports sent by hand from the Daily reports
page always have the link):

```json
"Alaga": { "PublicBaseUrl": "https://staging.your-domain.example" }
```

### 6c. Push notifications to the app tablets

Until this is set, staging sends no push notifications (it logs that once); the app tablets still
show a family's message when the room loads. The website sends through Firebase Cloud Messaging
with a service account key of the Firebase project (alaga-cfbd1):

1. In the Firebase console, open the project, then **Project settings → Service accounts**, and
   press **Generate new private key**. A JSON file downloads. It is a password: don't email it,
   don't put it in the repository or a shared folder, and don't send it to anyone.
2. In **Project settings → Cloud Messaging**, check that "Firebase Cloud Messaging API (V1)" says
   Enabled.
3. On the server, PowerShell as admin, make a folder only the website's app pool can read, and
   move the file there as `firebase-key.json`:

```powershell
New-Item -ItemType Directory -Force C:\ProgramData\Alaga\secrets
icacls C:\ProgramData\Alaga\secrets /inheritance:r /grant "IIS AppPool\AlagaWeb:(OI)(CI)R" /grant "Administrators:(OI)(CI)F" /grant "SYSTEM:(OI)(CI)F"
```

4. Add this to the website's `appsettings.Staging.json` and restart the site:

```json
"Push": { "Firebase": { "CredentialsFile": "C:\\ProgramData\\Alaga\\secrets\\firebase-key.json" } }
```

If the file isn't there, the website doesn't start, and the error names the setting. A
notification says only "New message from a family" and "Unlock the tablet to read it": no child's
name and no text, since it passes through Google's servers and shows on a screen in the room. Not
tested here: a real key, Firebase's servers, a device, and these commands on Windows.

### 6d. Alaga's support staff

The support console (Milestone 4.5) is open only to Alaga's own support staff. On staging, the demo
data adds `support@demo.alaga.test`. To make your own account support staff, add its email to the
migrations' `appsettings.Staging.json`; the next deploy makes the list of support staff match this
one, adding and removing people (an email with no account yet is skipped until it has one):

```json
"Support": { "Staff": [ "you@your-domain.example" ] }
```

With this set, the demo's support person is removed and added back by the demo data at the same
start, so it stays. Leave the setting out to keep the support staff as they are.

### 6e. The provinces centres can open in

An owner can add centres in Alberta and Ontario, the provinces Alaga has rules for. Leave this setting
out to offer both. To offer only one, add its two-letter code to the website's
`appsettings.Staging.json` and restart the site:

```json
"Provinces": { "Offered": "ON" }
```

Centres already open in the other province keep working; the setting only decides where a new one can
open. For more than one, separate the codes with commas (`"ON,AB"`). If a code isn't a province or
territory, the website doesn't start, and the error names the setting.

### 6f. Notifications on families' phones

There is nothing to set up for them, and no account to open. The first time a parent opens "Emails and
notifications", the website makes its own key, and keeps it encrypted in the database. Three things have
to be right on the server:

- **HTTPS to the outside.** The website calls the service of each parent's browser, on port 443:
  `fcm.googleapis.com` (Chrome), `*.push.apple.com` (Safari), `*.push.services.mozilla.com` (Firefox) and
  `*.notify.windows.com` (Edge). Most servers allow this already.
- **An `https://` address.** Browsers turn notifications on only for a site they reach that way. Set
  `Alaga:PublicBaseUrl` (step 6b) to it as well: it tells those services who sends.
- **Keys that outlive a restart.** The website encrypts its key with the keys that also protect sign-ins.
  When those are lost, every parent has to turn notifications on again, just as everyone has to sign in
  again. **Load User Profile** at `True` (step 4) keeps them. If people are signed out each time the site
  restarts, look in `%windir%\system32\inetsrv\config\applicationHost.config`: `setProfileEnvironment`
  must not be `false` for the pool ([Microsoft's page](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/advanced)).
  The website's log says "The key for families' notifications can't be read on this server" when it happened.

A copy of the database on another machine can't send to anybody's phone: it makes a key of its own, which
no parent's browser knows. Not tested here: the four services themselves, and these settings on Windows.

### 7. Turn on deploys

On GitHub, open **Settings → Secrets and variables → Actions → Variables** and add two repository
variables:

| Name | Value |
| --- | --- |
| `STAGING_DEPLOY` | `on` |
| `STAGING_WEB_STATUS_URL` | the website's status page as the server reaches it; for now `http://localhost/status` |

Then open **Actions → Deploy to staging → Run workflow** for the first deploy. After that, every
merge that passes CI deploys on its own. To pause deploys, set `STAGING_DEPLOY` to `off`.

On the server, `http://localhost/status` should now say the API is running in Staging and the
database is connected, and `http://localhost/signin` should accept `owner@demo.alaga.test` with
the demo password. "Time zones" there should say "Up to date"; if it says "Out of date", do step 1's
Windows updates.

## Nightly backups

Each night at 2:30 am Toronto time (3:30 am in summer), the **Back up staging** workflow runs on
the server's runner. SQL Server Express has no SQL Server Agent to schedule backups, so the runner
does it. It runs `deploy/Backup-Alaga.ps1`, which:

1. backs up `alagadb` to SQL Server's default backup folder, to a file named after the day of the
   week (`alagadb-Mon.bak` to `alagadb-Sun.bak`), so the last seven nights are kept;
2. restores that backup to a copy, `alagadb_restorecheck`, reads its migrations and accounts, and
   drops the copy. A backup that doesn't restore fails the run, and GitHub emails you about a
   failed run.

It starts with the deploys, when `STAGING_DEPLOY` is `on`. To run it now, open **Actions → Back up
staging → Run workflow**; the log ends with "Backed up and restored alagadb". If your SQL Server
isn't `localhost\SQLEXPRESS`, add a repository variable `STAGING_SQL_CONNECTION`, such as
`Server=MYSERVER\SQL2022;Database=master;Integrated Security=True;TrustServerCertificate=True`.
Don't put a password in it: repository variables aren't secret.

The backups sit on the same machine as the database, so they don't survive a lost disk. Copy the
backup folder somewhere else (another drive, or a synced folder) if staging data matters to you.
The folder is SQL Server's default backup folder, which SSMS shows under the server's
**Properties → Database Settings**.

To open a backup yourself, in SSMS right-click **Databases → Restore Database**, choose
**Device**, pick a `.bak` file, and give the database a new name, such as `alagadb_copy`, so it
doesn't replace the real one.

## When a deploy fails

The run's log on GitHub (Actions → Deploy to staging) shows each step and why it stopped.

- **"appsettings.Staging.json is missing"**: a file from step 6 isn't there or has the wrong name.
  Nothing was changed.
- **"The migrator stopped with exit code 1"**: the database update failed; the log above it says
  why. The previous build is back online. With "Login failed", check step 5's account names.
- **"did not come up within 120 seconds"**: the new build is in place but doesn't answer. The
  error includes the last answer. "database not connected" points at step 5 or 6.
- **"running scripts is disabled on this system"**: Windows blocks PowerShell scripts. In
  PowerShell as admin, run `Set-ExecutionPolicy RemoteSigned -Scope LocalMachine`.
- **HTTP 500.19 or 500.21**: the Hosting Bundle is missing or was installed before IIS. Reinstall
  it and restart IIS.
- **HTTP 500.30 "failed to start"**: in that site's `web.config`, set `stdoutLogEnabled="true"`,
  create a `logs` folder in the site folder, give `IIS_IUSRS` write access to it, recycle the pool
  and read the log. Deploys keep the `logs` folder but replace `web.config`, so the next deploy
  turns the log off again.
- **Pages load but buttons do nothing**: the WebSocket Protocol feature isn't installed.
- **The job waits with "Waiting for a runner"**: the runner's service isn't running, or it lacks
  the `alaga-staging` label.

If a deploy stops after the sites went offline, they show "Alaga is being updated". Run the
workflow again once the cause is fixed. To bring the previous files back by hand instead, delete
`app_offline.htm` from `C:\inetpub\alaga\api` and `C:\inetpub\alaga\web`.

## Deploying by hand

Download the `alaga-staging` artifact from a run of **Deploy to staging** (or of the publish job),
unzip it, and in PowerShell on the server run:

```powershell
.\deploy\Deploy-Alaga.ps1 -Package . -WebStatusUrl http://localhost/status
```
