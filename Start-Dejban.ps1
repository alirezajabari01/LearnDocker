$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
$previousConnection = $env:ConnectionStrings__Database
try {
    foreach ($name in @('SQL_PASSWORD', 'RABBITMQ_DEFAULT_PASS')) {
        if (-not [Environment]::GetEnvironmentVariable($name, 'Process')) {
            $secret = Read-Host $name -AsSecureString
            [Environment]::SetEnvironmentVariable($name,
                [System.Net.NetworkCredential]::new('', $secret).Password, 'Process')
        }
    }
    # Compose quotes SQL passwords in its connection strings.
    if ($env:SQL_PASSWORD.Contains('"')) { throw 'Use an SQL password without double quotes.' }
    docker compose config --quiet
    if ($LASTEXITCODE -ne 0) { throw 'Compose configuration is invalid.' }
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'EF tool restore failed.' }
    docker compose stop mission notification
    if ($LASTEXITCODE -ne 0) { throw 'Could not stop services before migration.' }
    docker compose up -d --wait sqlserver rabbitmq
    if ($LASTEXITCODE -ne 0) { throw 'SQL or RabbitMQ is not ready.' }

    foreach ($service in @('PersonnelService', 'MissionService', 'NotificationService')) {
        $connection = [System.Data.Common.DbConnectionStringBuilder]::new()
        $connection['Server'] = '127.0.0.1,14330'
        $connection['Database'] = $service.Replace('Service', 'Db')
        $connection['User ID'] = 'sa'
        $connection['Password'] = $env:SQL_PASSWORD
        $connection['Encrypt'] = 'True'
        $connection['TrustServerCertificate'] = 'True'
        $env:ConnectionStrings__Database = $connection.ConnectionString
        dotnet ef database update --project $service
        if ($LASTEXITCODE -ne 0) { throw "Migration failed: $service" }
    }
    docker compose up --build -d
    if ($LASTEXITCODE -ne 0) { throw 'Build or startup failed.' }
    Write-Output 'Open http://localhost:5500'
}
finally {
    $env:ConnectionStrings__Database = $previousConnection
    Pop-Location
}
