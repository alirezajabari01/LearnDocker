$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    # Docker Compose reads credentials from the local .env file automatically.
    docker compose up -d --build --no-deps mission
    if ($LASTEXITCODE -ne 0) { throw 'Mission build or startup failed.' }
}
finally {
    Pop-Location
}
