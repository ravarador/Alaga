<#
.SYNOPSIS
    Tests deploy/Backup-Alaga.ps1 against a real SQL Server.

.DESCRIPTION
    Needs the environment variable ALAGA_TEST_SQL: a connection string for an administrator on a
    disposable SQL Server (CI starts one in a container; see ci.yml). The test creates its own
    databases and a "runner" login with only the rights deploy/README.md gives the server's runner
    (db_owner on the database, dbcreator on the server), and runs the backup as that login.
    Exits with 1 if any test fails.
#>
Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

$backupScript = [System.IO.Path]::Combine($PSScriptRoot, '..', '..', 'deploy', 'Backup-Alaga.ps1')
$adminConnection = $env:ALAGA_TEST_SQL
if ([string]::IsNullOrWhiteSpace($adminConnection)) { throw 'Set ALAGA_TEST_SQL to an administrator connection string.' }
$runnerPassword = 'Bk-' + [guid]::NewGuid().ToString('N').Substring(0, 12) + 'x!'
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

function Invoke-Admin([string] $sql) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $adminConnection
    $connection.Open()
    try {
        $command = $connection.CreateCommand()
        $command.CommandText = $sql
        $command.CommandTimeout = 120
        return $command.ExecuteScalar()
    }
    finally { $connection.Dispose() }
}

function Get-RunnerConnection {
    $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $adminConnection
    $builder['User ID'] = 'alaga_backup_runner'
    $builder['Password'] = $runnerPassword
    $builder['Initial Catalog'] = 'master'
    return $builder.ConnectionString
}

# A database shaped like Alaga's, for the parts the backup reads.
function New-TestDatabase([string] $name, [switch] $WithoutMigrations) {
    Invoke-Admin "CREATE DATABASE [$name];" | Out-Null
    $rows = if ($WithoutMigrations) { '' } else { "INSERT [$name].dbo.__EFMigrationsHistory VALUES (N'20261105_First', N'10.0');" }
    Invoke-Admin @"
CREATE TABLE [$name].dbo.__EFMigrationsHistory (MigrationId nvarchar(150) PRIMARY KEY, ProductVersion nvarchar(32));
$rows
CREATE TABLE [$name].dbo.AspNetUsers (Id nvarchar(450) PRIMARY KEY);
INSERT [$name].dbo.AspNetUsers VALUES (N'a'), (N'b');
"@ | Out-Null
    Invoke-Admin "USE [$name]; CREATE USER alaga_backup_runner FOR LOGIN alaga_backup_runner; ALTER ROLE db_owner ADD MEMBER alaga_backup_runner;" | Out-Null
}

function Remove-TestDatabase([string] $name) {
    Invoke-Admin "IF DB_ID(N'$name') IS NOT NULL BEGIN ALTER DATABASE [$name] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$name]; END" | Out-Null
}

# SQL Server in a fresh container takes a while to accept logins.
for ($i = 1; ; $i++) {
    try { Invoke-Admin 'SELECT 1' | Out-Null; break }
    catch { if ($i -ge 30) { throw "SQL Server did not accept a login: $($_.Exception.Message)" }; Start-Sleep -Seconds 3 }
}
Invoke-Admin @"
IF SUSER_ID(N'alaga_backup_runner') IS NULL CREATE LOGIN alaga_backup_runner WITH PASSWORD = N'$runnerPassword';
ALTER SERVER ROLE dbcreator ADD MEMBER alaga_backup_runner;
"@ | Out-Null

Test-Case 'A backup is written, restored to a copy that opens, and the copy is dropped' {
    New-TestDatabase 'alagadb_bk1'
    try {
        & $backupScript -ConnectionString (Get-RunnerConnection) -Database 'alagadb_bk1' -CopyName 'alagadb_bk1_check' -FileName 'alagadb_bk1-test.bak' | Out-Host

        Assert-True ((Invoke-Admin "SELECT DB_ID(N'alagadb_bk1_check')") -is [DBNull]) 'the copy is dropped afterwards'
        $folder = [string] (Invoke-Admin "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000))")
        $name = [string] (Invoke-Admin "SELECT TOP (1) name FROM msdb.dbo.backupset WHERE database_name = N'alagadb_bk1' ORDER BY backup_finish_date DESC")
        Assert-True ($name -eq 'Alaga nightly backup of alagadb_bk1') "SQL Server recorded the backup under its label (found '$name', folder $folder)"
        $device = [string] (Invoke-Admin "SELECT TOP (1) m.physical_device_name FROM msdb.dbo.backupset b JOIN msdb.dbo.backupmediafamily m ON m.media_set_id = b.media_set_id WHERE b.database_name = N'alagadb_bk1' ORDER BY b.backup_finish_date DESC")
        Assert-True ($device -like '*alagadb_bk1-test.bak') "the file went to the default backup folder ($device)"
        Assert-True ($device.StartsWith($folder.TrimEnd('\', '/'))) "the file is in $folder ($device)"
    }
    finally { Remove-TestDatabase 'alagadb_bk1'; Remove-TestDatabase 'alagadb_bk1_check' }
}

Test-Case 'Running it again overwrites the same file instead of adding to it' {
    New-TestDatabase 'alagadb_bk2'
    try {
        foreach ($run in 1, 2) {
            & $backupScript -ConnectionString (Get-RunnerConnection) -Database 'alagadb_bk2' -CopyName 'alagadb_bk2_check' -FileName 'alagadb_bk2-test.bak' | Out-Host
        }
        $positions = [int] (Invoke-Admin "SELECT MAX(b.position) FROM msdb.dbo.backupset b WHERE b.database_name = N'alagadb_bk2'")
        Assert-True ($positions -eq 1) "each backup is the only one in its file (largest position $positions)"
    }
    finally { Remove-TestDatabase 'alagadb_bk2'; Remove-TestDatabase 'alagadb_bk2_check' }
}

Test-Case 'A backup of a database with no migrations fails the check, and the copy is still dropped' {
    New-TestDatabase 'alagadb_bk3' -WithoutMigrations
    try {
        $failed = $null
        try { & $backupScript -ConnectionString (Get-RunnerConnection) -Database 'alagadb_bk3' -CopyName 'alagadb_bk3_check' -FileName 'alagadb_bk3-test.bak' | Out-Host }
        catch { $failed = $_.Exception.Message }

        Assert-True ($failed -match 'no migrations applied') "the run fails and says why ($failed)"
        Assert-True ((Invoke-Admin "SELECT DB_ID(N'alagadb_bk3_check')") -is [DBNull]) 'the copy is dropped afterwards'
    }
    finally { Remove-TestDatabase 'alagadb_bk3'; Remove-TestDatabase 'alagadb_bk3_check' }
}

Test-Case 'A database that does not exist fails with its name' {
    $failed = $null
    try { & $backupScript -ConnectionString (Get-RunnerConnection) -Database 'alagadb_missing' -FileName 'missing.bak' | Out-Host }
    catch { $failed = $_.Exception.Message }
    Assert-True ($failed -match 'no database named alagadb_missing') "the run fails and names the database ($failed)"
}

Test-Case 'A file name with a folder in it is refused' {
    $failed = $null
    try { & $backupScript -ConnectionString (Get-RunnerConnection) -Database 'alagadb' -FileName '../elsewhere.bak' | Out-Host }
    catch { $failed = $_.Exception.Message }
    Assert-True ($failed -match 'must be a file name') "the run is refused ($failed)"
}

# Pooled connections keep the login signed in, which would stop the drop.
[System.Data.SqlClient.SqlConnection]::ClearAllPools()
Invoke-Admin "DROP LOGIN alaga_backup_runner;" | Out-Null

Write-Host ''
Write-Host "Backup script tests: $($script:passes) passed, $($script:failures) failed (PowerShell $($PSVersionTable.PSVersion))"
if ($script:failures -gt 0) { exit 1 }
