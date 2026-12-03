<#
.SYNOPSIS
    Puts one Alaga build onto the staging server's IIS sites.

.DESCRIPTION
    The deploy workflow (.github/workflows/deploy-staging.yml) runs this on the server, through
    the GitHub Actions runner installed there. You can also run it by hand from a downloaded
    build. deploy/README.md describes the one-time server setup it expects.

    1. Checks that the package has the api, web and migrations folders and that each server
       folder already has its settings file (appsettings.Staging.json). Deploys never write
       settings, so the connection strings stay on the server.
    2. Takes the API and the website offline with app_offline.htm. IIS then stops both apps and
       releases their files.
    3. Replaces the migrator's files and runs it. If it fails, the old API and website come back
       online unchanged and the deploy stops with an error.
    4. Replaces the API's and website's files, keeping each folder's settings file and logs.
    5. Brings both back online and waits until their status pages answer.

    The script only reads and writes files and calls the apps over HTTP, so the account that runs
    it needs write access to the site folder but not administrator rights. Written for Windows
    PowerShell 5.1, which every Windows has, and also runs in PowerShell 7.

.EXAMPLE
    .\Deploy-Alaga.ps1 -Package C:\Downloads\alaga-staging -WebStatusUrl https://staging.example.ca/status
#>
[CmdletBinding()]
param(
    # Folder holding the build: api, web and migrations, as the deploy workflow publishes them.
    [Parameter(Mandatory = $true)]
    [string] $Package,

    # Folder holding the IIS sites' folders: api, web and migrations.
    [string] $SiteRoot = 'C:\inetpub\alaga',

    # ASP.NET Core environment. It picks the settings file (appsettings.<Environment>.json) and
    # must match the environment the build was published for.
    [string] $Environment = 'Staging',

    # The API's status endpoint, as the server itself reaches it. Empty skips the check.
    [string] $ApiStatusUrl = 'http://localhost:5080/api/status',

    # The website's status page. Empty skips the check.
    [string] $WebStatusUrl = '',

    # How long to wait for each status page after the apps come back.
    [int] $StatusTimeoutSeconds = 120,

    # The migrator's file name. Only the tests change it, to run on Linux.
    [string] $MigratorName = 'Alaga.MigrationService.exe'
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

$settingsFile = "appsettings.$Environment.json"
$offlineFile = 'app_offline.htm'
# Files in a server folder that a deploy never replaces or deletes.
$kept = @($settingsFile, $offlineFile, 'logs')
$retries = 20
$retryDelaySeconds = 3

function Write-Step([string] $text) {
    Write-Host "==> $text"
}

# IIS can take a few seconds to release an app's files after app_offline.htm appears, so file
# operations are retried for up to a minute.
function Invoke-WithRetry([string] $what, [scriptblock] $action) {
    for ($attempt = 1; ; $attempt++) {
        try {
            & $action
            return
        }
        catch {
            if ($attempt -ge $retries) {
                throw "Could not $what after $retries attempts: $($_.Exception.Message)"
            }
            Start-Sleep -Seconds $retryDelaySeconds
        }
    }
}

function Set-Offline([string] $folder) {
    $path = Join-Path $folder $offlineFile
    Set-Content -LiteralPath $path -Encoding UTF8 -Value @(
        '<!DOCTYPE html>',
        '<html lang="en"><head><meta charset="utf-8"><title>Alaga is updating</title></head>',
        '<body><p>Alaga is being updated. Please try again in a minute.</p></body></html>'
    )
}

function Set-Online([string] $folder) {
    $path = Join-Path $folder $offlineFile
    if (Test-Path -LiteralPath $path) {
        Invoke-WithRetry "remove $path" { Remove-Item -LiteralPath $path -Force }
    }
}

function Copy-Build([string] $from, [string] $to) {
    foreach ($old in @(Get-ChildItem -LiteralPath $to -Force)) {
        if ($kept -notcontains $old.Name) {
            $oldPath = $old.FullName
            Invoke-WithRetry "remove $oldPath" { Remove-Item -LiteralPath $oldPath -Recurse -Force }
        }
    }
    foreach ($new in @(Get-ChildItem -LiteralPath $from -Force)) {
        if ($kept -notcontains $new.Name) {
            $newPath = $new.FullName
            Invoke-WithRetry "copy $newPath" { Copy-Item -LiteralPath $newPath -Destination $to -Recurse -Force }
        }
    }
}

function Wait-ForStatus([string] $name, [string] $url, [scriptblock] $isHealthy) {
    if ([string]::IsNullOrWhiteSpace($url)) {
        Write-Host "    Skipped the $name check: no address given."
        return
    }
    $deadline = (Get-Date).AddSeconds($StatusTimeoutSeconds)
    $last = 'no answer yet'
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 15
            $problem = & $isHealthy $response.Content
            if (-not $problem) {
                Write-Host "    $name is up: $url"
                return
            }
            $last = $problem
        }
        catch {
            $last = $_.Exception.Message
        }
        Start-Sleep -Seconds 3
    }
    throw "$name did not come up within $StatusTimeoutSeconds seconds at $url. Last answer: $last"
}

# 1. Check the package and the server.
foreach ($folder in @($Package, $SiteRoot)) {
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) { throw "The folder $folder does not exist." }
}
# Full paths, so changing folder to run the migrator doesn't change what they point at.
$Package = (Resolve-Path -LiteralPath $Package).Path
$SiteRoot = (Resolve-Path -LiteralPath $SiteRoot).Path
Write-Step "Checking the package in $Package and the sites in $SiteRoot"
$folders = @{}
foreach ($name in @('migrations', 'api', 'web')) {
    $source = Join-Path $Package $name
    if (-not (Test-Path -LiteralPath $source -PathType Container)) {
        throw "The package has no '$name' folder (looked for $source)."
    }
    $target = Join-Path $SiteRoot $name
    $settings = Join-Path $target $settingsFile
    if (-not (Test-Path -LiteralPath $settings -PathType Leaf)) {
        throw "$settings is missing. Create it once by hand, as deploy/README.md describes; deploys never write settings."
    }
    $folders[$name] = @{ Source = $source; Target = $target }
}
$migrator = Join-Path $folders.migrations.Source $MigratorName
if (-not (Test-Path -LiteralPath $migrator -PathType Leaf)) {
    throw "The package has no migrator ($migrator)."
}

# 2. Take the API and the website offline.
Write-Step 'Taking the API and the website offline'
Set-Offline $folders.api.Target
Set-Offline $folders.web.Target

# 3. Update the database. If that fails, the old apps come back on the old schema.
Write-Step 'Updating the database'
$previousEnvironment = $env:DOTNET_ENVIRONMENT
$exitCode = -1
$pushed = $false
try {
    Copy-Build $folders.migrations.Source $folders.migrations.Target
    Push-Location -LiteralPath $folders.migrations.Target
    $pushed = $true
    # The migrator reads appsettings.<environment>.json from the folder it runs in.
    $env:DOTNET_ENVIRONMENT = $Environment
    & (Join-Path $folders.migrations.Target $MigratorName)
    $exitCode = $LASTEXITCODE
}
catch {
    # For example, a file stayed locked, or the .NET runtime is missing so the migrator can't start.
    Write-Host "    The database update could not run: $($_.Exception.Message)"
    $exitCode = -1
}
finally {
    if ($pushed) { Pop-Location }
    $env:DOTNET_ENVIRONMENT = $previousEnvironment
}
if ($exitCode -ne 0) {
    Write-Step 'The database update failed; putting the previous API and website back online'
    Set-Online $folders.api.Target
    Set-Online $folders.web.Target
    throw "The migrator stopped with exit code $exitCode. Its log is above. The previous build is still running."
}

# 4. Replace the API and the website.
Write-Step 'Copying the new API and website'
Copy-Build $folders.api.Source $folders.api.Target
Copy-Build $folders.web.Source $folders.web.Target

# 5. Bring them back and check them.
Write-Step 'Bringing the API and the website back online'
Set-Online $folders.api.Target
Set-Online $folders.web.Target

Wait-ForStatus 'The API' $ApiStatusUrl {
    param($content)
    $status = $content | ConvertFrom-Json
    if ($status.environment -ne $Environment) { return "environment is '$($status.environment)', expected '$Environment'" }
    if (-not $status.database.connected) { return "database not connected: $($status.database.error)" }
    return $null
}
Wait-ForStatus 'The website' $WebStatusUrl {
    param($content)
    if ($content -notmatch 'data-testid="database-status"[^>]*>Connected<') { return 'the status page does not show the database as Connected' }
    return $null
}

Write-Step 'Deployed'
