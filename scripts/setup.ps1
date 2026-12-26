# Prepares this machine for local development. Safe to run again.
# Needs no administrator rights. Everything is stored under %LOCALAPPDATA%, outside the repo.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not (Test-Path $Dotnet)) { throw "The .NET 10 SDK was not found at $Dotnet. See README.md." }
if (-not (Test-Path "$PgBin\postgres.exe")) { throw "PostgreSQL 18 was not found at $PgBin. See README.md." }

function New-Secret {
    $bytes = New-Object byte[] 24
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes); $rng.Dispose()
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

if (-not (Test-Path "$PgData\PG_VERSION")) {
    $owner = New-Secret; $app = New-Secret; $portal = New-Secret

    # Saved first, so an interrupted setup never leaves a database with a lost password.
    $base = "Host=127.0.0.1;Port=$PgPort;Database=clinic"
    $project = Join-Path $root 'src\Clinic.Web'
    & $Dotnet user-secrets set 'ConnectionStrings:Owner'  "$base;Username=clinic_owner;Password=$owner" --project $project | Out-Null
    & $Dotnet user-secrets set 'ConnectionStrings:App'    "$base;Username=clinic_app;Password=$app" --project $project | Out-Null
    & $Dotnet user-secrets set 'ConnectionStrings:Portal' "$base;Username=clinic_portal;Password=$portal" --project $project | Out-Null

    $pwFile = Join-Path $ClinicDev 'init.pw'
    [IO.File]::WriteAllText($pwFile, $owner)
    try {
        & "$PgBin\initdb.exe" -D $PgData -U clinic_owner -E UTF8 --locale=C --auth=scram-sha-256 --pwfile=$pwFile | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'initdb failed.' }
    } finally { Remove-Item $pwFile }
    Add-Content "$PgData\postgresql.conf" "`nlisten_addresses = '127.0.0.1'`nport = $PgPort`n" -Encoding ascii

    & (Join-Path $PSScriptRoot 'db-start.ps1')
    $sql = @"
CREATE ROLE clinic_app LOGIN PASSWORD '$app' NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
CREATE ROLE clinic_portal LOGIN PASSWORD '$portal' NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
CREATE DATABASE clinic;
"@
    $env:PGPASSWORD = $owner
    try {
        $sql | & "$PgBin\psql.exe" -h 127.0.0.1 -p $PgPort -U clinic_owner -d postgres -v ON_ERROR_STOP=1 -q
        if ($LASTEXITCODE -ne 0) { throw 'Creating the database users failed.' }
    } finally { $env:PGPASSWORD = $null }

    Write-Host 'Database created. Passwords are in .NET user secrets, not in the repo.'
} else {
    & (Join-Path $PSScriptRoot 'db-start.ps1')
    Write-Host 'Database already exists.'
}
