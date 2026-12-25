param(
    [ValidateSet("RabbitMQ", "AzureServiceBus", "All")]
    [string]$Transport = "All"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$envFile = Join-Path $repoRoot ".env"

if (-not (Test-Path $envFile)) {
    throw ".env file not found at repository root."
}

# Load .env values into this process only.
foreach ($line in Get-Content $envFile) {
    $match = [regex]::Match(
        $line,
        '^\s*(?<key>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?<value>.*)$'
    )

    if (-not $match.Success) {
        continue
    }

    $key = $match.Groups["key"].Value
    $value = $match.Groups["value"].Value.Trim()

    if (($value.StartsWith('"') -and $value.EndsWith('"')) -or
        ($value.StartsWith("'") -and $value.EndsWith("'"))) {
        $value = $value.Substring(1, $value.Length - 2)
    }

    [Environment]::SetEnvironmentVariable(
        $key,
        $value,
        "Process"
    )
}

# Explicit isolated RabbitMQ test broker.
$env:RABBITMQ_TEST_HOST = "127.0.0.1"
$env:RABBITMQ_TEST_AMQP_PORT = "5673"
$env:RABBITMQ_TEST_VIRTUAL_HOST = "/"

# Azure Service Bus Emulator.
$env:ASB_TEST_EMULATOR_HOST = "127.0.0.2"

$env:ASB_TEST_CONNECTION_STRING = "Endpoint=sb://127.0.0.2;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"

$env:ASB_TEST_ADMIN_CONNECTION_STRING = "Endpoint=sb://127.0.0.1:5300;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"

$env:ASB_TEST_TOPIC_NAME = "incident-created"
$env:ASB_TEST_SUBSCRIPTION_PREFIX = "messaging-it"

$testProject = Join-Path $repoRoot `
    "tests\Messaging.Transport.IntegrationTests\Messaging.Transport.IntegrationTests.csproj"

$arguments = @(
    "test",
    $testProject,
    "--configuration",
    "Release"
)

if ($Transport -ne "All") {
    $arguments += @("--filter", "Transport=$Transport")
}

Write-Host "Running messaging integration tests: $Transport"

Push-Location $repoRoot

try {
    & dotnet @arguments

    if ($LASTEXITCODE -ne 0) {
        throw "Messaging integration tests failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}
