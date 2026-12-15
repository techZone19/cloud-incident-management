Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Resolve infrastructure and repository paths
$repositoryRoot = Join-Path $PSScriptRoot "../.."

$envFile = Join-Path $repositoryRoot ".env"

$templateFile = Join-Path $PSScriptRoot "definitions.json"

$outputFile = Join-Path $PSScriptRoot "definitions.local.json"

# Validate required input files
if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw "Required .env file was not found."
}

if (-not (Test-Path -LiteralPath $templateFile -PathType Leaf)) {
    throw "RabbitMQ definitions template was not found."
}

# Load local environment configuration
$settings = @{}

foreach ($line in Get-Content -LiteralPath $envFile) {
    $line = $line.Trim()

    # Skip empty lines and comments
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

# Required RabbitMQ configuration
$requiredKeys = @(
    "RABBITMQ_ADMIN_USER",
    "RABBITMQ_ADMIN_PASSWORD",
    "RABBITMQ_PUBLISHER_USER",
    "RABBITMQ_PUBLISHER_PASSWORD"
)

# Validate required configuration
foreach ($key in $requiredKeys) {
    if (-not $settings.ContainsKey($key) -or
        [string]::IsNullOrWhiteSpace($settings[$key])) {
        throw "Missing required configuration: $key"
    }
}

# Ensure separate service identities
if ($settings["RABBITMQ_ADMIN_USER"] -eq
    $settings["RABBITMQ_PUBLISHER_USER"]) {
    throw "Administrator and publisher must use separate identities."
}

if ($settings["RABBITMQ_ADMIN_PASSWORD"] -ceq
    $settings["RABBITMQ_PUBLISHER_PASSWORD"]) {
    throw "Administrator and publisher must use different passwords."
}

Write-Information "RabbitMQ configuration validated successfully." -InformationAction Continue

# Generate RabbitMQ-compatible salted SHA-256 password hash
function Get-RabbitMqPasswordHash {
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute(
        'PSAvoidUsingPlainTextForPassword',
        '',
        Justification = 'RabbitMQ password hashing requires UTF-8 password bytes. The password is not logged or returned.'
    )]
    param (
        [Parameter(Mandatory = $true)]
        [string]$Password
    )

    # Generate a cryptographically secure random salt
    $salt = New-Object byte[] 4

    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()

    try {
        $rng.GetBytes($salt)
    }
    finally {
        $rng.Dispose()
    }

    # Convert password into UTF-8 bytes
    $passwordBytes = [System.Text.Encoding]::UTF8.GetBytes($Password)

    # Combine salt and password
    $inputBytes = [byte[]]($salt + $passwordBytes)

    # Calculate SHA-256 hash
    $sha256 = [System.Security.Cryptography.SHA256]::Create()

    try {
        $hash = $sha256.ComputeHash($inputBytes)
    }
    finally {
        $sha256.Dispose()
    }

    # Combine salt and hash, then encode as Base64
    $result = [byte[]]($salt + $hash)

    return [System.Convert]::ToBase64String($result)
}

$adminPasswordHash = Get-RabbitMqPasswordHash `
    -Password $settings["RABBITMQ_ADMIN_PASSWORD"]

$publisherPasswordHash = Get-RabbitMqPasswordHash `
    -Password $settings["RABBITMQ_PUBLISHER_PASSWORD"]

# Validate expected RabbitMQ hash format
if ($adminPasswordHash.Length -ne 48 -or
    $publisherPasswordHash.Length -ne 48) {
    throw "Invalid RabbitMQ password hash format."
}

Write-Information "RabbitMQ password hashes generated successfully." -InformationAction Continue

# Load the version-controlled topology
$definitions = Get-Content `
    -LiteralPath $templateFile `
    -Raw | ConvertFrom-Json

# Define RabbitMQ users
$users = @(
    @{
        name = $settings["RABBITMQ_ADMIN_USER"]
        password_hash = $adminPasswordHash
        hashing_algorithm = "rabbit_password_hashing_sha256"
        tags = @("administrator")
    },
    @{
        name = $settings["RABBITMQ_PUBLISHER_USER"]
        password_hash = $publisherPasswordHash
        hashing_algorithm = "rabbit_password_hashing_sha256"
        tags = @()
    }
)

# Define virtual host permissions
$permissions = @(
    @{
        user = $settings["RABBITMQ_ADMIN_USER"]
        vhost = "/"
        configure = ".*"
        write = ".*"
        read = ".*"
    },
    @{
        user = $settings["RABBITMQ_PUBLISHER_USER"]
        vhost = "/"
        configure = "^$"
        write = '^incidents\.exchange$'
        read = "^$"
    }
)

# Merge security configuration into topology
$definitions | Add-Member `
    -MemberType NoteProperty `
    -Name "users" `
    -Value $users `
    -Force

$definitions | Add-Member `
    -MemberType NoteProperty `
    -Name "permissions" `
    -Value $permissions `
    -Force

# Serialize the complete configuration
$json = $definitions | ConvertTo-Json -Depth 20

# Write UTF-8 JSON without a byte order mark
$utf8 = New-Object System.Text.UTF8Encoding($false)

[System.IO.File]::WriteAllText(
    $outputFile,
    $json,
    $utf8
)

Write-Information "RabbitMQ local definitions generated successfully." -InformationAction Continue
