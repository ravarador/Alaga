<#
.SYNOPSIS
    Backs up the staging database, then proves the backup restores.

.DESCRIPTION
    The nightly workflow (.github/workflows/staging-backup.yml) runs this on the staging server
    through the GitHub Actions runner. You can also run it by hand.

    1. Backs up the database to SQL Server's default backup folder, in a file named after the
       day of the week (alagadb-Mon.bak and so on), with checksums. Each file is overwritten a
       week later, so seven nightly backups are kept and nothing needs deleting.
    2. Restores that file to a copy (alagadb_restorecheck), reads the copy, and drops it. A
       backup that can't be restored fails the run.

    SQL Server Express has no SQL Server Agent, which is why a scheduled workflow runs the backup.
    The account that runs this needs BACKUP rights on the database (db_owner gives them) and the
    dbcreator server role for the restore check (deploy/README.md, step 5). Written for Windows
    PowerShell 5.1, which every Windows has, and also runs in PowerShell 7.

.EXAMPLE
    .\Backup-Alaga.ps1
.EXAMPLE
    .\Backup-Alaga.ps1 -ConnectionString 'Server=localhost\SQLEXPRESS;Database=master;Integrated Security=True;TrustServerCertificate=True'
#>
[CmdletBinding()]
param(
    # Where SQL Server is. The database in it doesn't matter: the script names its databases.
    [string] $ConnectionString = 'Server=localhost\SQLEXPRESS;Database=master;Integrated Security=True;TrustServerCertificate=True',

    # The database to back up.
    [string] $Database = 'alagadb',

    # The copy the restore check makes and then drops.
    [string] $CopyName = 'alagadb_restorecheck',

    # Which file to write. Only the tests change it.
    [string] $FileName = ''
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

function Write-Step([string] $text) {
    Write-Host "==> $text"
}

# Brackets a name for T-SQL, so a database name can't change the statement.
function Quote-Name([string] $name) {
    return '[' + $name.Replace(']', ']]') + ']'
}

function Invoke-Sql($connection, [string] $sql, [hashtable] $parameters = @{}) {
    $command = $connection.CreateCommand()
    $command.CommandText = $sql
    # Backups and restores can take a while; never time out.
    $command.CommandTimeout = 0
    foreach ($key in $parameters.Keys) {
        [void] $command.Parameters.AddWithValue($key, $parameters[$key])
    }
    $table = New-Object System.Data.DataTable
    $reader = $command.ExecuteReader()
    try { $table.Load($reader) } finally { $reader.Dispose() }
    return , $table
}

if ([string]::IsNullOrWhiteSpace($FileName)) {
    $FileName = '{0}-{1}.bak' -f $Database, (Get-Date).DayOfWeek.ToString().Substring(0, 3)
}
if ($FileName -match '[\\/]') {
    throw "FileName must be a file name, not a path: backups go to SQL Server's default backup folder."
}

$connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
# Show SQL Server's own messages, such as "BACKUP DATABASE successfully processed ...".
$connection.add_InfoMessage({ param($sender, $e) Write-Host "    $($e.Message)" })
$connection.Open()
try {
    $folder = (Invoke-Sql $connection "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000)) AS Folder").Rows[0].Folder
    $dataFolder = (Invoke-Sql $connection "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)) AS Folder").Rows[0].Folder
    $separator = if ($folder -match '\\') { '\' } else { '/' }
    $backupFile = $folder.TrimEnd('\', '/') + $separator + $FileName

    # 1. Back up.
    Write-Step "Backing up $Database to $backupFile"
    $exists = (Invoke-Sql $connection 'SELECT DB_ID(@name) AS Id' @{ '@name' = $Database }).Rows[0].Id
    if ($exists -is [DBNull]) { throw "There is no database named $Database." }
    [void] (Invoke-Sql $connection "BACKUP DATABASE $(Quote-Name $Database) TO DISK = @file WITH INIT, FORMAT, CHECKSUM, NAME = @label" @{
        '@file'  = $backupFile
        '@label' = "Alaga nightly backup of $Database"
    })

    # 2. Restore it to a copy, read the copy, and drop it.
    Write-Step "Restoring the backup to $CopyName to prove it works"
    $files = Invoke-Sql $connection 'RESTORE FILELISTONLY FROM DISK = @file' @{ '@file' = $backupFile }
    $moves = @()
    $parameters = @{ '@file' = $backupFile }
    $index = 0
    foreach ($row in $files.Rows) {
        $extension = if ($row.Type -eq 'L') { 'ldf' } else { 'mdf' }
        $target = $dataFolder.TrimEnd('\', '/') + $separator + "$CopyName-$index.$extension"
        $moves += "MOVE @logical$index TO @physical$index"
        $parameters["@logical$index"] = [string] $row.LogicalName
        $parameters["@physical$index"] = $target
        $index++
    }
    $copy = Quote-Name $CopyName
    [void] (Invoke-Sql $connection "RESTORE DATABASE $copy FROM DISK = @file WITH CHECKSUM, REPLACE, RECOVERY, $($moves -join ', ')" $parameters)
    try {
        $migrations = (Invoke-Sql $connection "SELECT COUNT(*) AS N FROM $copy.dbo.__EFMigrationsHistory").Rows[0].N
        $accounts = (Invoke-Sql $connection "SELECT COUNT(*) AS N FROM $copy.dbo.AspNetUsers").Rows[0].N
        Write-Host "    The copy opens: $migrations migrations applied, $accounts accounts."
        if ($migrations -lt 1) { throw "The restored copy has no migrations applied, so the backup is of an empty database." }
    }
    finally {
        [void] (Invoke-Sql $connection "ALTER DATABASE $copy SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE $copy;")
    }
}
finally {
    $connection.Dispose()
}

Write-Step "Backed up and restored $Database ($backupFile)"
