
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

$queryProject = Join-Path $repositoryRoot `
    "src/Services/IncidentQuery/IncidentQuery.Api/IncidentQuery.Api.csproj"

# Read local environment configuration.
if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw "Required .env file was not found."
}

$settings = @{}

foreach ($line in Get-Content -LiteralPath $envFile) {
    $line = $line.Trim()

    if ([string]::IsNullOrWhiteSpace($line) -or
        $line.StartsWith("#")) {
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
    "INCIDENT_QUERY_DB_PASSWORD"
)

foreach ($key in $requiredKeys) {
    if (-not $settings.ContainsKey($key) -or
        [string]::IsNullOrWhiteSpace($settings[$key])) {
        throw "Missing required configuration: $key"
    }
}

$saPassword = $settings["MSSQL_SA_PASSWORD"]
$readerPassword = $settings["INCIDENT_QUERY_DB_PASSWORD"]

if ($readerPassword.Length -gt 128) {
    throw "Query reader password cannot exceed 128 characters."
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

# Read a connection string from a project's User Secrets.
function Get-UserSecretConnectionString {
    param (
        [Parameter(Mandatory)]
        [string]$ProjectPath,

        [Parameter(Mandatory)]
        [string]$Key
    )

    $output = & dotnet user-secrets list --project $ProjectPath 2>&1

    if ($LASTEXITCODE -ne 0) {
        throw "Unable to read User Secrets for $ProjectPath."
    }

    $line = $output |
        Where-Object {
            $_ -match ('^\s*' + [regex]::Escape($Key) + '\s*=')
        } |
        Select-Object -First 1

    if (-not $line) {
        throw "Required User Secret '$Key' was not found."
    }

    return ($line -split "=", 2)[1].Trim()
}

# Extract the database name without displaying the connection string.


function Get-DatabaseName {
    param (
        [Parameter(Mandatory)]
        [string]$ConnectionString,

        [Parameter(Mandatory)]
        [string]$ServiceName
    )

    $databaseSetting = $ConnectionString -split ';' |
        Where-Object {
            $_ -match '^\s*(Database|Initial Catalog)\s*='
        } |
        Select-Object -First 1

    if (-not $databaseSetting) {
        throw "Database property not found for $ServiceName."
    }

    $databaseName = ($databaseSetting -split '=', 2)[1].Trim()
    $databaseName = $databaseName.Trim('"').Trim("'")

    if ([string]::IsNullOrWhiteSpace($databaseName)) {
        throw "Database name is empty for $ServiceName."
    }

    return $databaseName
}

$workerConnectionString = Get-UserSecretConnectionString `
    -ProjectPath $workerProject `
    -Key "ConnectionStrings:IncidentDatabase"

$queryConnectionString = Get-UserSecretConnectionString `
    -ProjectPath $queryProject `
    -Key "ConnectionStrings:IncidentReadDatabase"

$workerDatabase = Get-DatabaseName `
    -ConnectionString $workerConnectionString `
    -ServiceName "Incident Processing Worker"

$queryDatabase = Get-DatabaseName `
    -ConnectionString $queryConnectionString `
    -ServiceName "Incident Query API"

if ($workerDatabase -cne $queryDatabase) {
    throw "Worker and Query API must use the same database."
}

Write-Host "Database configuration validated."
Write-Host "Target database: $workerDatabase"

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

$databaseLiteral = ConvertTo-SqlUnicodeLiteral $workerDatabase
$readerPasswordLiteral = ConvertTo-SqlUnicodeLiteral $readerPassword

# The SQL is sent through standard input. Passwords are not written
# to a SQL file or included in sqlcmd command-line arguments.
$sql = @"
SET NOCOUNT ON;

DECLARE @DatabaseName sysname = $databaseLiteral;
DECLARE @ReaderPassword nvarchar(128) = $readerPasswordLiteral;
DECLARE @LoginName sysname = N'incident_query_reader';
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
        N' WITH PASSWORD = ' + QUOTENAME(@ReaderPassword, '''') +
        N', DEFAULT_DATABASE = ' + QUOTENAME(@DatabaseName) +
        N', CHECK_POLICY = ON;';
END
ELSE
BEGIN
    SET @DynamicSql =
        N'ALTER LOGIN ' + QUOTENAME(@LoginName) +
        N' WITH PASSWORD = ' + QUOTENAME(@ReaderPassword, '''') +
        N', DEFAULT_DATABASE = ' + QUOTENAME(@DatabaseName) +
        N', CHECK_POLICY = ON;';
END;

EXEC sys.sp_executesql @DynamicSql;

SET @DynamicSql =
    N'USE ' + QUOTENAME(@DatabaseName) + N';
      IF DATABASE_PRINCIPAL_ID(N''incident_query_reader'') IS NULL
      BEGIN
          CREATE USER [incident_query_reader]
          FOR LOGIN [incident_query_reader];
      END
      ELSE
      BEGIN
          ALTER USER [incident_query_reader]
          WITH LOGIN = [incident_query_reader];
      END;

      GRANT SELECT ON OBJECT::dbo.Incidents
      TO [incident_query_reader];';

EXEC sys.sp_executesql @DynamicSql;

PRINT N'Query API SQL login and read-only permissions provisioned successfully.';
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
        throw "SQL provisioning failed. sqlcmd exit code: $sqlCmdExitCode."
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

Write-Host "Query API database provisioning completed successfully."
