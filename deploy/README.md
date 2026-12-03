# The staging server

Staging is a private copy of Alaga on your own Windows server, in IIS (decision 2026-12-02). Each
time CI passes on `main`, GitHub publishes the build and a GitHub Actions runner on the server
installs it: it takes the site offline for a moment, updates the database, puts the new files in
place and checks that the site answers. You never copy files by hand.

Staging holds **demo data only**: the demo organisations and the test logins, which share one
password. Anyone who finds the address can sign in to that demo data, so never put real children's
or families' records on staging.

## What was tested, and what wasn't

Tested in the pull request that added this, on Linux:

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

**Not tested, because there is no Windows server or IIS here:** the IIS and Hosting Bundle install,
the app pools, Windows logins to SQL Server for the app pools and the runner, folder permissions,
the runner's install and service account, WebSockets through IIS, and HTTPS.

## One-time setup

Do these once, as an administrator on the server.

### 1. IIS and the .NET Hosting Bundle

1. IIS with the **WebSocket Protocol** feature. The website is a Blazor Server app; without
   WebSockets, buttons do nothing.
   - Windows Server (PowerShell as admin): `Install-WindowsFeature Web-Server, Web-WebSockets -IncludeManagementTools`
   - Windows 10 or 11: *Turn Windows features on or off* → Internet Information Services →
     World Wide Web Services → Application Development Features → **WebSocket Protocol**.
2. The **.NET 10 Windows Hosting Bundle** from https://dotnet.microsoft.com/download/dotnet/10.0.
   Install it *after* IIS, then restart IIS with `net stop was /y` and `net start w3svc`. You don't
   need the .NET SDK on the server.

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
the demo password.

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
