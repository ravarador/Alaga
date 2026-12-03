<#
.SYNOPSIS
    Tests deploy/Deploy-Alaga.ps1 against folders in a temporary directory.

.DESCRIPTION
    Runs without IIS or SQL Server: a small script stands in for the migrator and records what
    it saw, and a local HTTP listener stands in for the API's status endpoint. CI runs this file
    with PowerShell 7 on Linux and with Windows PowerShell 5.1 on Windows (see ci.yml).
    Exits with 1 if any test fails.
#>
Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

$deployScript = [System.IO.Path]::Combine($PSScriptRoot, '..', '..', 'deploy', 'Deploy-Alaga.ps1')
$onWindows = [System.IO.Path]::DirectorySeparatorChar -eq '\'
$script:failures = 0
$script:passes = 0

function Assert-True([bool] $condition, [string] $message) {
    if (-not $condition) { throw "Expected: $message" }
}

function Test-Case([string] $name, [scriptblock] $body) {
    try {
        & $body
        $script:passes++
        Write-Host "PASS  $name"
    }
    catch {
        $script:failures++
        Write-Host "FAIL  $name"
        Write-Host "      $($_.Exception.Message)"
    }
}

function Write-File([string] $path, [string] $text) {
    $folder = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
    Set-Content -LiteralPath $path -Value $text -Encoding ASCII
}

function Read-File([string] $path) {
    return (Get-Content -LiteralPath $path -Raw).Trim()
}

# A stand-in for the migrator. It records the environment, the folder it ran in and whether the
# API and website were offline, then exits with FAKE_MIGRATOR_EXIT (0 when unset).
function Write-FakeMigrator([string] $folder) {
    if ($onWindows) {
        $name = 'Alaga.MigrationService.cmd'
        Write-File (Join-Path $folder $name) (@(
            '@echo off',
            'set record="%~dp0..\..\migrator-ran.txt"',
            'echo env=%DOTNET_ENVIRONMENT%> %record%',
            'echo cwd=%CD%>> %record%',
            'if exist "%~dp0..\api\app_offline.htm" echo api offline>> %record%',
            'if exist "%~dp0..\web\app_offline.htm" echo web offline>> %record%',
            'if "%FAKE_MIGRATOR_EXIT%"=="" exit /b 0',
            'exit /b %FAKE_MIGRATOR_EXIT%'
        ) -join "`r`n")
    }
    else {
        $name = 'Alaga.MigrationService.sh'
        $path = Join-Path $folder $name
        Write-File $path (@(
            '#!/bin/sh',
            'd=$(dirname "$0")',
            'record="$d/../../migrator-ran.txt"',
            'echo "env=$DOTNET_ENVIRONMENT" > "$record"',
            'echo "cwd=$(pwd)" >> "$record"',
            '[ -f "$d/../api/app_offline.htm" ] && echo "api offline" >> "$record"',
            '[ -f "$d/../web/app_offline.htm" ] && echo "web offline" >> "$record"',
            'exit ${FAKE_MIGRATOR_EXIT:-0}'
        ) -join "`n")
        & chmod +x $path
    }
    return $name
}

# A temporary root with a new build in package/ and the previous build in site/.
function New-Scenario([switch] $WithoutWebSettings) {
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("alaga-deploy-" + [guid]::NewGuid().ToString('N'))
    $package = Join-Path $root 'package'
    $site = Join-Path $root 'site'

    Write-File (Join-Path $package 'api/Alaga.Api.dll') 'new api'
    Write-File (Join-Path $package 'web/Alaga.Web.dll') 'new web'
    Write-File (Join-Path $package 'web/wwwroot/app.css') 'new css'
    # A build's own appsettings file must never replace the server's.
    Write-File (Join-Path $package 'web/appsettings.Staging.json') 'from the build'
    $migrator = Write-FakeMigrator (Join-Path $package 'migrations')

    Write-File (Join-Path $site 'api/Alaga.Api.dll') 'old api'
    Write-File (Join-Path $site 'api/Removed.dll') 'old file no longer in the build'
    Write-File (Join-Path $site 'web/Alaga.Web.dll') 'old web'
    Write-File (Join-Path $site 'web/logs/stdout.log') 'old log'
    Write-File (Join-Path $site 'migrations/Old.dll') 'old migrator'
    Write-File (Join-Path $site 'api/appsettings.Staging.json') 'api server settings'
    Write-File (Join-Path $site 'migrations/appsettings.Staging.json') 'migrator server settings'
    if (-not $WithoutWebSettings) {
        Write-File (Join-Path $site 'web/appsettings.Staging.json') 'web server settings'
    }

    return @{ Root = $root; Package = $package; Site = $site; Migrator = $migrator }
}

function Invoke-Deploy($scenario, [hashtable] $extra = @{}) {
    $arguments = @{
        Package              = $scenario.Package
        SiteRoot             = $scenario.Site
        MigratorName         = $scenario.Migrator
        ApiStatusUrl         = ''
        WebStatusUrl         = ''
        StatusTimeoutSeconds = 5
    }
    foreach ($key in $extra.Keys) { $arguments[$key] = $extra[$key] }
    & $deployScript @arguments | Out-Host
}

# Serves one fixed answer at http://localhost:<port>/ in a background job until stopped.
function Start-FakeStatus([string] $body) {
    $port = Get-Random -Minimum 20000 -Maximum 40000
    $job = Start-Job -ArgumentList $port, $body -ScriptBlock {
        param($port, $body)
        $listener = New-Object System.Net.HttpListener
        $listener.Prefixes.Add("http://localhost:$port/")
        $listener.Start()
        while ($true) {
            $context = $listener.GetContext()
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($body)
            $context.Response.ContentType = 'application/json'
            $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
            $context.Response.Close()
        }
    }
    $url = "http://localhost:$port/api/status"
    # Wait for the listener to start.
    for ($i = 0; $i -lt 40; $i++) {
        try { Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 2 | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
    }
    return @{ Job = $job; Url = $url }
}

function Stop-FakeStatus($fake) {
    Stop-Job $fake.Job
    Remove-Job $fake.Job -Force
}

Test-Case 'A deploy replaces the build, keeps server settings and logs, and migrates while offline' {
    $s = New-Scenario
    $environmentBefore = $env:DOTNET_ENVIRONMENT
    try {
        Invoke-Deploy $s

        Assert-True ((Read-File "$($s.Site)/api/Alaga.Api.dll") -eq 'new api') 'the new API files'
        Assert-True ((Read-File "$($s.Site)/web/Alaga.Web.dll") -eq 'new web') 'the new website files'
        Assert-True ((Read-File "$($s.Site)/web/wwwroot/app.css") -eq 'new css') 'new files in subfolders'
        Assert-True (-not (Test-Path "$($s.Site)/api/Removed.dll")) 'files no longer in the build are removed'
        Assert-True (-not (Test-Path "$($s.Site)/migrations/Old.dll")) 'the old migrator files are removed'
        Assert-True ((Read-File "$($s.Site)/web/appsettings.Staging.json") -eq 'web server settings') "the server's settings, not the build's"
        Assert-True ((Read-File "$($s.Site)/api/appsettings.Staging.json") -eq 'api server settings') "the API's server settings"
        Assert-True ((Read-File "$($s.Site)/web/logs/stdout.log") -eq 'old log') 'logs are kept'
        Assert-True (-not (Test-Path "$($s.Site)/api/app_offline.htm")) 'the API is back online'
        Assert-True (-not (Test-Path "$($s.Site)/web/app_offline.htm")) 'the website is back online'

        $record = Read-File "$($s.Root)/migrator-ran.txt"
        Assert-True ($record -match 'env=Staging') "the migrator ran in Staging (it recorded: $record)"
        Assert-True ($record -match 'api offline') 'the API was offline while the database changed'
        Assert-True ($record -match 'web offline') 'the website was offline while the database changed'
        $ranIn = (Resolve-Path "$($s.Site)/migrations").Path.TrimEnd('\', '/')
        $line = ($record -split "`r?`n" | Where-Object { $_ -like 'cwd=*' }) -replace '^cwd=', ''
        Assert-True ($line.Trim().TrimEnd('\', '/') -eq $ranIn) "the migrator ran in its own folder ($line, expected $ranIn)"
        Assert-True ($env:DOTNET_ENVIRONMENT -eq $environmentBefore) 'DOTNET_ENVIRONMENT is put back afterwards'
    }
    finally { Remove-Item -LiteralPath $s.Root -Recurse -Force }
}

Test-Case 'A failed migration brings the previous API and website back and stops the deploy' {
    $s = New-Scenario
    $env:FAKE_MIGRATOR_EXIT = '3'
    try {
        $failed = $null
        try { Invoke-Deploy $s } catch { $failed = $_.Exception.Message }

        Assert-True ($null -ne $failed) 'the deploy to fail'
        Assert-True ($failed -match 'exit code 3') "the error names the exit code ($failed)"
        Assert-True ((Read-File "$($s.Site)/api/Alaga.Api.dll") -eq 'old api') 'the previous API files'
        Assert-True ((Read-File "$($s.Site)/web/Alaga.Web.dll") -eq 'old web') 'the previous website files'
        Assert-True (-not (Test-Path "$($s.Site)/api/app_offline.htm")) 'the API is back online'
        Assert-True (-not (Test-Path "$($s.Site)/web/app_offline.htm")) 'the website is back online'
    }
    finally {
        Remove-Item Env:\FAKE_MIGRATOR_EXIT
        Remove-Item -LiteralPath $s.Root -Recurse -Force
    }
}

Test-Case 'A missing settings file stops the deploy before anything changes' {
    $s = New-Scenario -WithoutWebSettings
    try {
        $failed = $null
        try { Invoke-Deploy $s } catch { $failed = $_.Exception.Message }

        Assert-True ($failed -match 'appsettings\.Staging\.json is missing') "the error names the missing file ($failed)"
        Assert-True (-not (Test-Path "$($s.Root)/migrator-ran.txt")) 'the migrator did not run'
        Assert-True ((Read-File "$($s.Site)/api/Alaga.Api.dll") -eq 'old api') 'the API is untouched'
        Assert-True (-not (Test-Path "$($s.Site)/api/app_offline.htm")) 'the API was never taken offline'
    }
    finally { Remove-Item -LiteralPath $s.Root -Recurse -Force }
}

Test-Case 'The deploy passes when the API reports Staging with its database connected' {
    $s = New-Scenario
    $fake = Start-FakeStatus '{"apiVersion":"1.0","environment":"Staging","database":{"connected":true,"error":null}}'
    try {
        Invoke-Deploy $s @{ ApiStatusUrl = $fake.Url }
    }
    finally {
        Stop-FakeStatus $fake
        Remove-Item -LiteralPath $s.Root -Recurse -Force
    }
}

Test-Case 'The deploy fails when the API says its database is not connected' {
    $s = New-Scenario
    $fake = Start-FakeStatus '{"apiVersion":"1.0","environment":"Staging","database":{"connected":false,"error":"Login failed"}}'
    try {
        $failed = $null
        try { Invoke-Deploy $s @{ ApiStatusUrl = $fake.Url } } catch { $failed = $_.Exception.Message }

        Assert-True ($failed -match 'did not come up') "the deploy to fail ($failed)"
        Assert-True ($failed -match 'Login failed') "the error passes on the API's reason ($failed)"
    }
    finally {
        Stop-FakeStatus $fake
        Remove-Item -LiteralPath $s.Root -Recurse -Force
    }
}

Write-Host ''
Write-Host "Deploy script tests: $($script:passes) passed, $($script:failures) failed (PowerShell $($PSVersionTable.PSVersion))"
if ($script:failures -gt 0) { exit 1 }
