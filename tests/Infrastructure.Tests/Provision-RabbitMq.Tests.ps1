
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

        It "Rejects empty configuration values" {
            $configuration = $validConfiguration -replace `
                "^RABBITMQ_ADMIN_PASSWORD=.*$", `
                "RABBITMQ_ADMIN_PASSWORD="

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*Missing required configuration: RABBITMQ_ADMIN_PASSWORD*"
        }

        It "Rejects identical service identities" {
            $configuration = $validConfiguration -replace `
                "^RABBITMQ_PUBLISHER_USER=.*$", `
                "RABBITMQ_PUBLISHER_USER=test_admin"

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*must use separate identities*"
        }

        It "Rejects identical passwords" {
            $configuration = $validConfiguration -replace `
                "^RABBITMQ_PUBLISHER_PASSWORD=.*$", `
                "RABBITMQ_PUBLISHER_PASSWORD=synthetic-admin-123"

            Set-Content -LiteralPath $envPath `
                -Value $configuration

            { & $scriptPath } |
                Should -Throw "*must use different passwords*"
        }
    }

    Context "Definitions generation" {

        It "Generates valid JSON with two users" {
            & $scriptPath

            Test-Path -LiteralPath $outputPath |
                Should -BeTrue

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $definitions.users.Count | Should -Be 2
            $definitions.permissions.Count | Should -Be 2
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

        It "Preserves the version-controlled topology" {
            $template = Get-Content `
                -LiteralPath $templatePath -Raw |
                ConvertFrom-Json

            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            foreach ($property in @(
                "vhosts", "exchanges", "queues", "bindings"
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
    }

    Context "Password security" {

        It "Generates a valid salted SHA-256 password hash" {
            & $scriptPath

            $definitions = Get-Content `
                -LiteralPath $outputPath -Raw |
                ConvertFrom-Json

            $admin = $definitions.users |
                Where-Object { $_.name -eq "test_admin" }

            $admin.hashing_algorithm |
                Should -Be "rabbit_password_hashing_sha256"

            $admin.password_hash.Length |
                Should -Be 48

            $decoded = [Convert]::FromBase64String(
                $admin.password_hash
            )

            $decoded.Length | Should -Be 36

            $salt = [byte[]]($decoded[0..3])

            $passwordBytes = [Text.Encoding]::UTF8.GetBytes(
                "synthetic-admin-123"
            )

            $expectedHash = [Security.Cryptography.SHA256]::HashData(
                [byte[]]($salt + $passwordBytes)
            )

            $expected = [Convert]::ToBase64String(
                [byte[]]($salt + $expectedHash)
            )

            $admin.password_hash |
                Should -BeExactly $expected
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

            $firstAdmin = $first.users |
                Where-Object { $_.name -eq "test_admin" }

            $secondAdmin = $second.users |
                Where-Object { $_.name -eq "test_admin" }

            $firstAdmin.password_hash |
                Should -Not -BeExactly $secondAdmin.password_hash
        }

        It "Does not store plaintext passwords in generated definitions" {
            & $scriptPath

            $content = Get-Content `
                -LiteralPath $outputPath -Raw

            $content |
                Should -Not -Match "synthetic-admin-123"

            $content |
                Should -Not -Match "synthetic-publisher-456"
        }
    }
}
