
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repositoryRoot = [System.IO.Path]::GetFullPath(
    (Join-Path $PSScriptRoot "../..")
)

$envFile = Join-Path $repositoryRoot ".env"

$workerProject = Join-Path $repositoryRoot `
    "src/Services/IncidentProcessing/IncidentProcessing.Worker/IncidentProcessing.Worker.csproj"

# Read local environment configuration.
if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw "Required .env file was not found."
}

$settings = @{}

foreach ($line in Get-Content -LiteralPath $envFile) {
    $line = $line.Trim()

    if ([string]::IsNullOrWhiteSpace($line) -or $line.StartsWith("#")) {
        continue
    }

    $parts = $line -split "=", 2

    if ($parts.Count -ne 2) {
        throw "Invalid entry in .env file."
    }

    $key = $parts[0].Trim()
    $value = $parts[1].Trim()

    if ($settings.ContainsKey($key)) {
        throw "Duplicate configuration key: $key"
    }

    $settings[$key] = $value
}

$requiredKeys = @(
    "MSSQL_SA_PASSWORD",
    "INCIDENT_WORKER_DB_PASSWORD"
)

foreach ($key in $requiredKeys) {
    if (-not $settings.ContainsKey($key) -or
        [string]::IsNullOrWhiteSpace($settings[$key])) {
        throw "Missing required configuration: $key"
    }
}

$saPassword = $settings["MSSQL_SA_PASSWORD"]
$workerPassword = $settings["INCIDENT_WORKER_DB_PASSWORD"]

if ($workerPassword.Length -gt 128) {
    throw "Worker password cannot exceed 128 characters."
}

$sqlPort = 1433

if ($settings.ContainsKey("SQLSERVER_HOST_PORT") -and
    -not [string]::IsNullOrWhiteSpace($settings["SQLSERVER_HOST_PORT"])) {

    $parsedPort = 0

    if (-not [int]::TryParse(
        $settings["SQLSERVER_HOST_PORT"],
        [ref]$parsedPort
    ) -or $parsedPort -lt 1 -or $parsedPort -gt 65535) {
        throw "SQLSERVER_HOST_PORT must be a valid TCP port."
    }

    $sqlPort = $parsedPort
}

# Read the Worker's database connection string from User Secrets.
$output = & dotnet user-secrets list --project $workerProject 2>&1

if ($LASTEXITCODE -ne 0) {
    throw "Unable to read Worker User Secrets."
}

$connectionLine = $output |
    Where-Object {
        $_ -match '^\s*ConnectionStrings:IncidentDatabase\s*='
    } |
    Select-Object -First 1

if (-not $connectionLine) {
    throw "Worker database connection string was not found in User Secrets."
}

$connectionString = ($connectionLine -split "=", 2)[1].Trim()

# Extract the database name without displaying the connection string.
$databaseSetting = $connectionString -split ';' |
    Where-Object {
        $_ -match '^\s*(Database|Initial Catalog)\s*='
    } |
    Select-Object -First 1

if (-not $databaseSetting) {
    throw "Database property not found in Worker connection string."
}

$databaseName = ($databaseSetting -split '=', 2)[1].Trim()
$databaseName = $databaseName.Trim('"').Trim("'")

if ([string]::IsNullOrWhiteSpace($databaseName)) {
    throw "Worker database name is empty."
}

Write-Host "Database configuration validated."
Write-Host "Target database: $databaseName"

# Check that sqlcmd is available.
$sqlcmd = Get-Command sqlcmd -CommandType Application `
    -ErrorAction Stop

# Convert values into safely escaped SQL Unicode string literals.
function ConvertTo-SqlUnicodeLiteral {
    param (
        [Parameter(Mandatory)]
        [string]$Value
    )

    return "N'" + $Value.Replace("'", "''") + "'"
}

$databaseLiteral = ConvertTo-SqlUnicodeLiteral $databaseName
$workerPasswordLiteral = ConvertTo-SqlUnicodeLiteral $workerPassword

$sql = @"
SET NOCOUNT ON;

DECLARE @DatabaseName sysname = $databaseLiteral;
DECLARE @WorkerPassword nvarchar(128) = $workerPasswordLiteral;
DECLARE @LoginName sysname = N'incident_worker';
DECLARE @DynamicSql nvarchar(max);

IF DB_ID(@DatabaseName) IS NULL
BEGIN
    THROW 51000,
        'Target database does not exist. Apply the EF Core migration first.',
        1;
END;

SET @DynamicSql =
    N'USE ' + QUOTENAME(@DatabaseName) +
    N'; IF OBJECT_ID(N''dbo.Incidents'', N''U'') IS NULL
       BEGIN
           THROW 51001,
             ''dbo.Incidents table does not exist. Apply the EF Core migration first.'',
             1;
       END;';

EXEC sys.sp_executesql @DynamicSql;

IF NOT EXISTS (
    SELECT 1
    FROM sys.sql_logins
    WHERE name = @LoginName
)
BEGIN
    SET @DynamicSql =
        N'CREATE LOGIN ' + QUOTENAME(@LoginName) +
        N' WITH PASSWORD = ' + QUOTENAME(@WorkerPassword, '''') +
        N', DEFAULT_DATABASE = ' + QUOTENAME(@DatabaseName) +
        N', CHECK_POLICY = ON;';
END
ELSE
BEGIN
    SET @DynamicSql =
        N'ALTER LOGIN ' + QUOTENAME(@LoginName) +
        N' WITH PASSWORD = ' + QUOTENAME(@WorkerPassword, '''') +
        N', DEFAULT_DATABASE = ' + QUOTENAME(@DatabaseName) +
        N', CHECK_POLICY = ON;';
END;

EXEC sys.sp_executesql @DynamicSql;

SET @DynamicSql =
    N'USE ' + QUOTENAME(@DatabaseName) + N';

      IF DATABASE_PRINCIPAL_ID(N''incident_worker'') IS NULL
      BEGIN
          CREATE USER [incident_worker]
          FOR LOGIN [incident_worker];
      END
      ELSE
      BEGIN
          ALTER USER [incident_worker]
          WITH LOGIN = [incident_worker];
      END;

      -- Remove standard elevated database role memberships.
      IF IS_ROLEMEMBER(N''db_owner'', N''incident_worker'') = 1
          ALTER ROLE [db_owner] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_datareader'', N''incident_worker'') = 1
          ALTER ROLE [db_datareader] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_datawriter'', N''incident_worker'') = 1
          ALTER ROLE [db_datawriter] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_ddladmin'', N''incident_worker'') = 1
          ALTER ROLE [db_ddladmin] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_securityadmin'', N''incident_worker'') = 1
          ALTER ROLE [db_securityadmin] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_accessadmin'', N''incident_worker'') = 1
          ALTER ROLE [db_accessadmin] DROP MEMBER [incident_worker];

      IF IS_ROLEMEMBER(N''db_backupoperator'', N''incident_worker'') = 1
          ALTER ROLE [db_backupoperator] DROP MEMBER [incident_worker];

      GRANT SELECT, INSERT ON OBJECT::dbo.Incidents
      TO [incident_worker];

      DENY UPDATE, DELETE ON OBJECT::dbo.Incidents
      TO [incident_worker];';

EXEC sys.sp_executesql @DynamicSql;

PRINT N'Worker SQL login and restricted permissions provisioned successfully.';
"@

# Supply the SQL administrator password through the process environment.
$previousSqlCmdPassword =
    [Environment]::GetEnvironmentVariable("SQLCMDPASSWORD", "Process")

try {
    $env:SQLCMDPASSWORD = $saPassword

    $sql | & $sqlcmd.Source `
        -S "127.0.0.1,$sqlPort" `
        -U "sa" `
        -d "master" `
        -C `
        -b `
        -r 1 `
        -l 15

    $sqlCmdExitCode = $LASTEXITCODE

    if ($sqlCmdExitCode -ne 0) {
        throw "Worker SQL provisioning failed. sqlcmd exit code: $sqlCmdExitCode."
    }
}
finally {
    if ($null -eq $previousSqlCmdPassword) {
        Remove-Item Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue
    }
    else {
        $env:SQLCMDPASSWORD = $previousSqlCmdPassword
    }
}

Write-Host "Worker database provisioning completed successfully."
