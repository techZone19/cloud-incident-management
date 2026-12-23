
Describe "RabbitMQ provisioning" {

    BeforeAll {
        $repositoryRoot = Join-Path $PSScriptRoot "../.."

        $sourceDirectory = Join-Path `
            $repositoryRoot "infrastructure/rabbitmq"

        $validConfiguration = @(
            "RABBITMQ_ADMIN_USER=test_admin"
            "RABBITMQ_ADMIN_PASSWORD=synthetic-admin-123"
            "RABBITMQ_PUBLISHER_USER=test_publisher"
            "RABBITMQ_PUBLISHER_PASSWORD=synthetic-publisher-456"
            "RABBITMQ_CONSUMER_USER=incident_consumer"
            "RABBITMQ_CONSUMER_PASSWORD=synthetic-consumer-789"
        )
    }

    BeforeEach {
        # Create an isolated repository for each test
        $testRepository = Join-Path `
            $TestDrive ([guid]::NewGuid().ToString())

        $testDirectory = Join-Path `
            $testRepository "infrastructure/rabbitmq"

        New-Item -ItemType Directory `
            -Path $testDirectory -Force | Out-Null

        Copy-Item `
            -LiteralPath (Join-Path $sourceDirectory "provision-rabbitmq.ps1") `
            -Destination $testDirectory

        Copy-Item `
            -LiteralPath (Join-Path $sourceDirectory "definitions.json") `
            -Destination $testDirectory

        $scriptPath = Join-Path `
            $testDirectory "provision-rabbitmq.ps1"

        $templatePath = Join-Path `
            $testDirectory "definitions.json"

        $outputPath = Join-Path `
            $testDirectory "definitions.local.json"

        $alternateOutputPath = Join-Path `
            $testDirectory "definitions.quorum.local.json"

        $envPath = Join-Path $testRepository ".env"

        Set-Content -LiteralPath $envPath `
            -Value $validConfiguration
    }

    Context "Input validation" {

        It "Rejects a missing environment file" {
            Remove-Item -LiteralPath $envPath -Force

            { & $scriptPath } |
                Should -Throw "*Required .env file was not found*"

            Test-Path -LiteralPath $outputPath |
                Should -BeFalse
        }

        It "Rejects a missing definitions template" {
            Remove-Item -LiteralPath $templatePath

            { & $scriptPath } |
                Should -Throw "*definitions template was not found*"
        }

        It "Rejects an output path that overwrites the definitions template" {
            $originalTemplate = Get-Content `
                -LiteralPath $templatePath -Raw

            { & $scriptPath -OutputPath $templatePath } |
                Should -Throw "*cannot overwrite the version-controlled definitions template*"

            (Get-Content -LiteralPath $templatePath -Raw) |
                Should -BeExactly $originalTemplate
        }

        It "Rejects an output path that overwrites the environment file" {
            $originalEnvironment = Get-Content `
                -LiteralPath $envPath -Raw

            { & $scriptPath -OutputPath $envPath } |
                Should -Throw "*cannot overwrite the .env input file*"

            (Get-Content -LiteralPath $envPath -Raw) |
                Should -BeExactly $originalEnvironment
        }

        It "Rejects an empty or invalid output path" {
            { & $scriptPath -OutputPath "" } |
                Should -Throw "*OutputPath must not be empty*"

            $missingDirectoryPath = Join-Path `
                $testDirectory "missing/definitions.json"

            { & $scriptPath -OutputPath $missingDirectoryPath } |
                Should -Throw "*OutputPath directory does not exist*"
        }

        It "Rejects malformed configuration entries" {
            Add-Content -LiteralPath $envPath `
                -Value "INVALID_ENTRY"

            { & $scriptPath } |
                Should -Throw "*Invalid entry in .env file*"
        }

        It "Rejects duplicate configuration keys" {
            Add-Content -LiteralPath $envPath `
                -Value "RABBITMQ_ADMIN_USER=duplicate"

            { & $scriptPath } |
                Should -Throw "*Duplicate configuration key*"
        }

        It "Rejects missing configuration: <Key>" -ForEach @(
            @{ Key = "RABBITMQ_ADMIN_USER" }
            @{ Key = "RABBITMQ_ADMIN_PASSWORD" }
            @{ Key = "RABBITMQ_PUBLISHER_USER" }
            @{ Key = "RABBITMQ_PUBLISHER_PASSWORD" }
            @{ Key = "RABBITMQ_CONSUMER_USER" }
            @{ Key = "RABBITMQ_CONSUMER_PASSWORD" }
        ) {
            $configuration = $validConfiguration |
                Where-Object {
                    $_ -notlike "$Key=*"
                }

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*Missing required configuration: $Key*"
        }

        It "Rejects empty configuration values: <Key>" -ForEach @(
            @{ Key = "RABBITMQ_ADMIN_USER" }
            @{ Key = "RABBITMQ_ADMIN_PASSWORD" }
            @{ Key = "RABBITMQ_PUBLISHER_USER" }
            @{ Key = "RABBITMQ_PUBLISHER_PASSWORD" }
            @{ Key = "RABBITMQ_CONSUMER_USER" }
            @{ Key = "RABBITMQ_CONSUMER_PASSWORD" }
        ) {
            $configuration = $validConfiguration -replace `
                "^$Key=.*$", `
                "$Key="

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*Missing required configuration: $Key*"
        }

        It "Rejects duplicate usernames: <Key>" -ForEach @(
            @{ Key = "RABBITMQ_PUBLISHER_USER"; Value = "test_admin" }
            @{ Key = "RABBITMQ_CONSUMER_USER"; Value = "test_admin" }
            @{ Key = "RABBITMQ_CONSUMER_USER"; Value = "test_publisher" }
            @{ Key = "RABBITMQ_CONSUMER_USER"; Value = "TEST_ADMIN" }
        ) {
            $configuration = $validConfiguration -replace `
                "^$Key=.*$", `
                "$Key=$Value"

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*must use separate identities*"
        }

        It "Rejects duplicate passwords: <Key>" -ForEach @(
            @{ Key = "RABBITMQ_PUBLISHER_PASSWORD"; Value = "synthetic-admin-123" }
            @{ Key = "RABBITMQ_CONSUMER_PASSWORD"; Value = "synthetic-admin-123" }
            @{ Key = "RABBITMQ_CONSUMER_PASSWORD"; Value = "synthetic-publisher-456" }
        ) {
            $configuration = $validConfiguration -replace `
                "^$Key=.*$", `
                "$Key=$Value"

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*must use different passwords*"
        }

        It "Treats passwords with different casing as unique" {
            $configuration = $validConfiguration -replace `
                "^RABBITMQ_PUBLISHER_PASSWORD=.*$", `
                "RABBITMQ_PUBLISHER_PASSWORD=SYNTHETIC-ADMIN-123"

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            & $scriptPath

            Test-Path -LiteralPath $outputPath |
                Should -BeTrue
        }
    }

    Context "Definitions generation" {

        It "Uses the existing default output path when no output path is supplied" {
            & $scriptPath

            Test-Path -LiteralPath $outputPath |
                Should -BeTrue
            Test-Path -LiteralPath $alternateOutputPath |
                Should -BeFalse
        }

        It "Generates to an alternate output without replacing the default output" {
            $defaultContents = '{"existing":"default output"}'
            [System.IO.File]::WriteAllText(
                $outputPath,
                $defaultContents)

            & $scriptPath -OutputPath $alternateOutputPath

            Test-Path -LiteralPath $alternateOutputPath |
                Should -BeTrue
            (Get-Content -LiteralPath $outputPath -Raw) |
                Should -BeExactly $defaultContents

            $definitions = Get-Content `
                -LiteralPath $alternateOutputPath -Raw |
                ConvertFrom-Json
            $definitions.users.Count | Should -Be 3
            $definitions.permissions.Count | Should -Be 3
        }

        It "Generates valid JSON with three users" {
            & $scriptPath

            Test-Path -LiteralPath $outputPath |
                Should -BeTrue

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $definitions.users.Count | Should -Be 3
            $definitions.permissions.Count | Should -Be 3
        }

        It "Accepts comments and empty lines" {
            Add-Content -LiteralPath $envPath `
                -Value @("", "# Test comment", "   ")

            & $scriptPath

            Test-Path -LiteralPath $outputPath |
                Should -BeTrue
        }

        It "Assigns administrator privileges correctly" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $admin = $definitions.users |
                Where-Object { $_.name -eq "test_admin" }

            $permission = $definitions.permissions |
                Where-Object { $_.user -eq "test_admin" }

            $admin.tags | Should -Contain "administrator"

            $permission.vhost | Should -Be "/"
            $permission.configure | Should -Be ".*"
            $permission.write | Should -Be ".*"
            $permission.read | Should -Be ".*"
        }

        It "Restricts publisher permissions" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $publisher = $definitions.users |
                Where-Object { $_.name -eq "test_publisher" }

            $permission = $definitions.permissions |
                Where-Object { $_.user -eq "test_publisher" }

            $publisher.tags.Count | Should -Be 0

            $permission.vhost | Should -Be "/"
            $permission.configure | Should -Be '^$'
            $permission.read | Should -Be '^$'
            $permission.write | Should -Be '^incidents\.exchange$'
        }

        It "Restricts consumer permissions to reading the incidents queue" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $consumer = $definitions.users |
                Where-Object { $_.name -eq "incident_consumer" }

            $permission = $definitions.permissions |
                Where-Object { $_.user -eq "incident_consumer" }

            $consumer.tags.Count | Should -Be 0

            $permission.vhost | Should -Be "/"
            $permission.configure | Should -Be '^$'
            $permission.write | Should -Be '^$'
            $permission.read | Should -Be '^incidents\.queue$'
        }

        It "Preserves the version-controlled topology" {
            $template = Get-Content `
                -LiteralPath $templatePath -Raw |
                ConvertFrom-Json

            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            foreach ($property in @(
                "vhosts", "exchanges", "queues", "bindings", "policies"
            )) {
                $actual = ConvertTo-Json `
                    -InputObject $definitions.$property `
                    -Depth 20 -Compress

                $expected = ConvertTo-Json `
                    -InputObject $template.$property `
                    -Depth 20 -Compress

                $actual | Should -BeExactly $expected
            }
        }

        It "Generates the configured dead-letter topology and policy" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $deadLetterExchange = $definitions.exchanges |
                Where-Object { $_.name -eq "incidents.dlx" }

            $deadLetterQueue = $definitions.queues |
                Where-Object { $_.name -eq "incidents.dlq" }

            $mainQueue = $definitions.queues |
                Where-Object { $_.name -eq "incidents.queue" }

            $deadLetterBinding = $definitions.bindings |
                Where-Object {
                    $_.source -eq "incidents.dlx" -and
                    $_.destination -eq "incidents.dlq"
                }

            $policy = $definitions.policies |
                Where-Object {
                    $_.name -eq "incidents-dead-letter-policy"
                }

            $deadLetterExchange.vhost | Should -Be "/"
            $deadLetterExchange.type | Should -Be "direct"
            $deadLetterExchange.durable | Should -BeTrue
            $deadLetterExchange.auto_delete | Should -BeFalse

            $deadLetterQueue.vhost | Should -Be "/"
            $deadLetterQueue.durable | Should -BeTrue
            $deadLetterQueue.auto_delete | Should -BeFalse
            $deadLetterQueue.arguments."x-queue-type" | Should -Be "quorum"

            $mainQueue.vhost | Should -Be "/"
            $mainQueue.durable | Should -BeTrue
            $mainQueue.auto_delete | Should -BeFalse
            $mainQueue.arguments."x-queue-type" | Should -Be "quorum"

            $deadLetterBinding.vhost | Should -Be "/"
            $deadLetterBinding.destination_type | Should -Be "queue"
            $deadLetterBinding.routing_key | Should -Be "incident.failed"

            $policy.vhost | Should -Be "/"
            $policy.pattern | Should -Be '^incidents\.queue$'
            $policy."apply-to" | Should -Be "queues"
            $policy.priority | Should -Be 0
            $policy.definition."dead-letter-exchange" |
                Should -Be "incidents.dlx"
            $policy.definition."dead-letter-routing-key" |
                Should -Be "incident.failed"
            $policy.definition."dead-letter-strategy" |
                Should -Be "at-least-once"
            $policy.definition.overflow |
                Should -Be "reject-publish"
            @($policy.definition.PSObject.Properties.Name).Count |
                Should -Be 4
        }
    }

    Context "Password security" {

        It "Generates valid salted SHA-256 password hashes for all users" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $passwordByUser = @{
                test_admin = "synthetic-admin-123"
                test_publisher = "synthetic-publisher-456"
                incident_consumer = "synthetic-consumer-789"
            }

            foreach ($user in $definitions.users) {
                $hashIsValid = $false

                if ($user.hashing_algorithm -eq
                    "rabbit_password_hashing_sha256" -and
                    $user.password_hash.Length -eq 48) {
                    $decoded = [Convert]::FromBase64String(
                        $user.password_hash
                    )

                    if ($decoded.Length -eq 36) {
                        $salt = [byte[]]($decoded[0..3])
                        $passwordBytes = [Text.Encoding]::UTF8.GetBytes(
                            $passwordByUser[$user.name]
                        )

                        $expectedHash = [Security.Cryptography.SHA256]::HashData(
                            [byte[]]($salt + $passwordBytes)
                        )

                        $expected = [Convert]::ToBase64String(
                            [byte[]]($salt + $expectedHash)
                        )

                        $hashIsValid = $user.password_hash -ceq $expected
                    }
                }

                $hashIsValid | Should -BeTrue
            }
        }

        It "Generates different salted hashes on repeated executions" {
            & $scriptPath

            $first = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            & $scriptPath

            $second = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            foreach ($firstUser in $first.users) {
                $secondUser = $second.users |
                    Where-Object { $_.name -eq $firstUser.name }

                ($firstUser.password_hash -cne $secondUser.password_hash) |
                    Should -BeTrue
            }
        }

        It "Does not store plaintext passwords in generated definitions" {
            & $scriptPath

            $content = Get-Content `
                -LiteralPath $outputPath -Raw

            $passwordByUser = @(
                "synthetic-admin-123",
                "synthetic-publisher-456",
                "synthetic-consumer-789"
            )
            $containsPlaintextPassword = $false

            foreach ($password in $passwordByUser) {
                if ($content.Contains($password)) {
                    $containsPlaintextPassword = $true
                }
            }

            $containsPlaintextPassword | Should -BeFalse
        }
    }
}
